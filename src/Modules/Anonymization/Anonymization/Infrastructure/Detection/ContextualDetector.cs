using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Находит кандидатов ФИО, организаций и адресов по явным текстовым признакам.
/// Свободное распознавание именованных сущностей (NER) требует отдельного детектора.
/// </summary>
internal sealed class ContextualDetector : RegexEntityDetector
{
    /// <summary>
    /// Граница, отделяющая подпись поля от соседнего слова.
    /// </summary>
    private const string LabelBoundary = @"(?<![\p{L}\p{N}_-])";

    /// <summary>
    /// Допустимый разделитель между подписью и значением.
    /// </summary>
    private const string FieldSeparator = @"[ \t]{0,8}:[ \t]{0,8}";

    /// <summary>
    /// Признак окончания контекстного поля.
    /// </summary>
    private const string FieldEnd = @"(?=[ \t]{0,16}(?:[;\r\n]|$))";

    // Поддерживаем два или три компонента кириллического ФИО, включая двойные фамилии.
    /// <summary>
    /// Ограниченный кириллический компонент имени.
    /// </summary>
    private const string NameWord = @"(?:[А-ЯЁ][а-яё]{1,39}|[А-ЯЁ]{2,40})";

    /// <summary>
    /// Компонент ФИО с поддержкой двойного имени.
    /// </summary>
    private const string NamePart = NameWord + @"(?:-" + NameWord + @")?";

    // Без подписи ищем только узнаваемую организационно-правовую форму с названием в парных кавычках.
    /// <summary>
    /// Ограниченное название организации в парных кавычках.
    /// </summary>
    private const string QuotedOrganizationName =
        @"(?:«[\p{L}\p{N}][^«»;\r\n]{0,126}»|""[\p{L}\p{N}][^"";\r\n]{0,126}"")";

    /// <summary>
    /// Форма организации с названием в кавычках.
    /// </summary>
    private const string LegalOrganization =
        @"(?:ООО|АО|ПАО|ЗАО|ОАО|НКО)[ \t]{1,8}" + QuotedOrganizationName;

    /// <summary>
    /// Контекстное правило явно подписанного ФИО.
    /// </summary>
    private static readonly Regex _personPattern = CreateRegex(
        LabelBoundary + @"(?i:ФИО|Ф\.И\.О\.?|контактное[ \t]{1,8}лицо|полное[ \t]{1,8}имя)" +
        FieldSeparator + @"(?<value>" + NamePart + @"(?:[ \t]{1,8}" + NamePart + @"){1,2})" +
        @"(?=[ \t]{0,16}(?:[;,.\r\n]|$))");

    /// <summary>
    /// Контекстное правило названия организации.
    /// </summary>
    private static readonly Regex _organizationPattern = CreateRegex(
        LabelBoundary + @"(?:(?i:организация|наименование[ \t]{1,8}организации|работодатель)" +
        FieldSeparator + @"(?<value>(?:" + LegalOrganization + "|" + QuotedOrganizationName +
        @"|[А-ЯЁA-Z][\p{L}\p{N}., /()'ёЁ\t-]{1,127}))" + FieldEnd +
        @"|(?<value>" + LegalOrganization + @"))");

    /// <summary>
    /// Контекстное правило подписанного адреса.
    /// </summary>
    private static readonly Regex _addressPattern = CreateRegex(
        LabelBoundary + @"(?i:адрес(?:[ \t]{1,8}(?:регистрации|проживания|доставки))?)" +
        FieldSeparator + @"(?<value>[\p{L}\p{N}][\p{L}\p{N} .,\t№/()-]{1,255})" + FieldEnd);

    /// <summary>
    /// Признаки адресного компонента улицы, города или дома.
    /// </summary>
    private static readonly Regex _addressComponentPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:(?:г\.|ул\.|пер\.|просп\.|пр-т|д\.|кв\.|корп\.)[ \t]{0,8}|" +
        @"(?:город|улица|переулок|проспект|дом|квартира|корпус|посёлок|поселок|село)[ \t]{1,8})[\p{L}\p{N}]",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Выполняет независимые проверки, сохраняя исходные координаты каждого значения.
    /// </summary>
    protected override void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        AddMatches(
            text,
            findings,
            _personPattern,
            EntityCategory.Person,
            cancellationToken);

        AddMatches(
            text,
            findings,
            _organizationPattern,
            EntityCategory.Organization,
            cancellationToken);

        AddMatches(
            text,
            findings,
            _addressPattern,
            EntityCategory.Address,
            cancellationToken);
    }

    /// <summary>
    /// Выделяет значение из именованной группы, проверяет контекст и добавляет находку без подписи поля.
    /// </summary>
    private static void AddMatches(
        SourceText text,
        List<Finding> findings,
        Regex pattern,
        EntityCategory category,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        for (Match match = pattern.Match(text.Value); match.Success; match = match.NextMatch())
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            ReadOnlySpan<char> candidate = value.ValueSpan.TrimEnd();

            // Последняя точка или запятая отделяет значение от окружающего предложения.
            while (!candidate.IsEmpty && candidate[^1] is '.' or ',')
            {
                candidate = candidate[..^1].TrimEnd();
            }

            if (candidate.IsEmpty || IsPlaceholder(candidate))
            {
                continue;
            }

            // Адресная подпись без улицы, города, дома или другого адресного компонента недостаточна.
            if (category == EntityCategory.Address && !_addressComponentPattern.IsMatch(candidate))
            {
                continue;
            }

            AddFinding(
                text,
                findings,
                value.Index,
                candidate.Length,
                category);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Отбрасывает распространённые обозначения отсутствующего значения в полях.
    /// </summary>
    private static bool IsPlaceholder(ReadOnlySpan<char> value)
    {
        return value.Equals("нет", StringComparison.OrdinalIgnoreCase)
            || value.Equals("не указано", StringComparison.OrdinalIgnoreCase)
            || value.Equals("неизвестно", StringComparison.OrdinalIgnoreCase);
    }
}
