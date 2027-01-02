using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Находит кандидатов ФИО, организаций и адресов по явным текстовым признакам.
/// Свободное распознавание именованных сущностей (NER) требует отдельного детектора.
/// </summary>
internal sealed class ContextualDetector : RegexEntityDetector, TextScanner.ICategorized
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

    /// <summary>
    /// Максимальная область поиска названия рядом с организационно-правовой формой.
    /// </summary>
    private const int MaximumOrganizationContext = 384;

    /// <summary>
    /// Узнаваемые российские организационно-правовые формы с независимым от регистра написанием.
    /// </summary>
    private const string LegalForm = @"(?i:ООО|ПАО|ЗАО|ОАО|АО|НКО)";

    /// <summary>
    /// Разделитель формы и названия, включая неразрывные пробелы офисных документов.
    /// </summary>
    private const string OrganizationSeparator = @"[\p{Zs}\t]{1,8}";

    /// <summary>
    /// Разделитель названия и формы в целиком ограниченном поле, включая запись через запятую.
    /// </summary>
    private const string OrganizationFieldSeparator =
        @"(?:[\p{Zs}]{0,2},[\p{Zs}]{0,8}|" + OrganizationSeparator + @")";

    /// <summary>
    /// Ограниченное название организации в парных кавычках.
    /// </summary>
    private const string QuotedOrganizationName =
        @"(?:«[\p{Zs}]{0,2}[\p{L}\p{N}][^«»;\r\n]{0,126}»|" +
        @"""[\p{Zs}]{0,2}[\p{L}\p{N}][^"";\r\n]{0,126}""|" +
        @"“[\p{Zs}]{0,2}[\p{L}\p{N}][^“”;\r\n]{0,126}”|" +
        @"„[\p{Zs}]{0,2}[\p{L}\p{N}][^„“;\r\n]{0,126}“|" +
        @"'[\p{Zs}]{0,2}[\p{L}\p{N}][^';\r\n]{0,126}'|" +
        @"‘[\p{Zs}]{0,2}[\p{L}\p{N}][^‘’;\r\n]{0,126}’)";

    /// <summary>
    /// Служебные слова реквизитов и полей, не принадлежащие соседнему названию без кавычек.
    /// </summary>
    private const string OrganizationStopWord =
        @"(?i:ООО|ПАО|ЗАО|ОАО|АО|НКО|ИНН|КПП|ОГРН|ОГРНИП|БИК|СНИЛС|ОКПО|ОКТМО|ОКВЭД|" +
        @"НДС|АДРЕС|ФИО|ТЕЛЕФОН|ПАСПОРТ|НОМЕР|ДАТА|КОД|СУММА|ВСЕГО|ИТОГО|ДОГОВОР|КОНТРАКТ|" +
        @"СЧ[ЕЁ]Т|НАКЛАДНАЯ|ПЛАТ[ЕЁ]Ж|ОПЛАТА|ПОСТАВЩИК|ПОЛУЧАТЕЛЬ|ПЛАТЕЛЬЩИК|КОНТРАГЕНТ|" +
        @"НАЗНАЧЕНИЕ|НАИМЕНОВАНИЕ|ОРГАНИЗАЦИЯ|УСЛУГИ|УСЛУГ|ТОВАРЫ|ТОВАР|БЕЗ|ЗА|ПО|ОТ|ДЛЯ|" +
        @"СОГЛАСНО|ОСНОВАНИИ|ОПЛАТИЛО|ОКАЗАЛО|ЗАКЛЮЧИЛО|ЗАРЕГИСТРИРОВАНО|ПРЕДОСТАВИЛО|" +
        @"ПОСТАВИЛО|ВЫПОЛНИЛО|СООБЩИЛО|ПЕРЕЧИСЛИЛО)";

    /// <summary>
    /// Слово названия без кавычек: прописные буквы с допустимыми цифрами и дефисами.
    /// </summary>
    private const string UpperOrganizationWord =
        @"(?!" + OrganizationStopWord + @"(?![\p{L}\p{N}_-]))" +
        @"(?:[А-ЯЁA-Z][А-ЯЁA-Z0-9&-]{1,39}|[0-9]{1,4}[А-ЯЁA-Z][А-ЯЁA-Z0-9&-]{0,35})" +
        @"(?![\p{L}\p{N}_-])";

    /// <summary>
    /// Короткая последовательность прописных слов с безопасной границей соседнего текстового поля.
    /// </summary>
    private const string UpperOrganizationName =
        UpperOrganizationWord + @"(?:[\p{Zs}]{1,8}" + UpperOrganizationWord + @"){0,7}";

    /// <summary>
    /// Слово названия смешанного регистра, допустимое только в целиком ограниченном поле.
    /// </summary>
    private const string MixedOrganizationWord =
        @"(?!" + OrganizationStopWord + @"(?![\p{L}\p{N}_-]))" +
        @"(?:[\p{L}][\p{L}\p{N}&-]{1,39}|[0-9]{1,4}[\p{L}][\p{L}\p{N}&-]{0,35})" +
        @"(?![\p{L}\p{N}_-])";

    /// <summary>
    /// Короткое название с прописной начальной буквой, целиком занимающее поле рядом с формой.
    /// </summary>
    private const string MixedOrganizationName =
        @"(?=[А-ЯЁA-Z0-9])" + MixedOrganizationWord +
        @"(?:[\p{Zs}]{1,8}" + MixedOrganizationWord + @"){0,3}";

    /// <summary>
    /// Находит только целую правовую форму, не совпадая с частью другого слова.
    /// </summary>
    private static readonly Regex _legalFormPattern = CreateRegex(
        LabelBoundary + LegalForm + @"(?![\p{L}\p{N}_-])");

    /// <summary>
    /// Определяет отдельно стоящую правовую форму без названия.
    /// </summary>
    private static readonly Regex _bareLegalFormPattern = CreateRegex(
        @"\A" + LegalForm + @"\z");

    /// <summary>
    /// Читает название в кавычках непосредственно после найденной формы.
    /// </summary>
    private static readonly Regex _quotedAfter = CreateRegex(
        @"\A" + OrganizationSeparator + QuotedOrganizationName + @"(?![\p{L}\p{N}_-])");

    /// <summary>
    /// Читает название в кавычках непосредственно перед найденной формой.
    /// </summary>
    private static readonly Regex _quotedBefore = CreateRegex(
        LabelBoundary + QuotedOrganizationName + OrganizationFieldSeparator + @"\z");

    /// <summary>
    /// Читает прописное название после формы, не обрезая более длинную последовательность слов.
    /// </summary>
    private static readonly Regex _upperAfter = CreateRegex(
        @"\A" + OrganizationSeparator + UpperOrganizationName +
        @"(?![\p{Zs}]{1,8}" + UpperOrganizationWord + @")");

    /// <summary>
    /// Читает прописное название перед формой, не захватывая служебные подписи полей.
    /// </summary>
    private static readonly Regex _upperBefore = CreateRegex(
        LabelBoundary + UpperOrganizationName + OrganizationSeparator + @"\z");

    /// <summary>
    /// Читает всё ограниченное поле после формы, включая допустимый смешанный регистр.
    /// </summary>
    private static readonly Regex _mixedAfter = CreateRegex(
        @"\A" + OrganizationFieldSeparator + MixedOrganizationName + @"\z");

    /// <summary>
    /// Читает всё ограниченное поле перед формой, включая допустимый смешанный регистр.
    /// </summary>
    private static readonly Regex _mixedBefore = CreateRegex(
        LabelBoundary + MixedOrganizationName + OrganizationFieldSeparator + @"\z");

    /// <summary>
    /// Обнаруживает предшествующее непрерывное прописное слово при ограничении длины названия.
    /// </summary>
    private static readonly Regex _upperTokenBefore = CreateRegex(
        LabelBoundary + UpperOrganizationWord + @"[\p{Zs}]{1,8}\z");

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
        LabelBoundary + @"(?i:организация|наименование[ \t]{1,8}организации|работодатель)" +
        FieldSeparator + @"(?<value>(?:" + QuotedOrganizationName +
        @"|[А-ЯЁA-Z][\p{L}\p{N}., /()'ёЁ\t-]{1,127}))" + FieldEnd);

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

        HashSet<int> legalStarts = AddLegalOrganizations(
            text,
            findings,
            cancellationToken);

        AddMatches(
            text,
            findings,
            _organizationPattern,
            EntityCategory.Organization,
            cancellationToken,
            legalStarts);

        AddMatches(
            text,
            findings,
            _addressPattern,
            EntityCategory.Address,
            cancellationToken);
    }

    /// <summary>
    /// Проверяет небольшой контекст только рядом с найденной правовой формой.
    /// </summary>
    private static HashSet<int> AddLegalOrganizations(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        var starts = new HashSet<int>();

        foreach (Match form in _legalFormPattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            int formEnd = form.Index + form.Length;
            int leftStart = Math.Max(
                0,
                form.Index - MaximumOrganizationContext);

            int rightLength = Math.Min(
                MaximumOrganizationContext,
                (int)text.Length - formEnd);

            string before = text.Value.Substring(
                leftStart,
                form.Index - leftStart);

            string after = text.Value.Substring(
                formEnd,
                rightLength);

            Match left = _quotedBefore.Match(before);
            Match right = _quotedAfter.Match(after);

            bool boundedUpperName = false;

            if (!left.Success && !right.Success)
            {
                // Смешанный регистр разрешён только когда форма и название целиком
                // занимают сегмент. В свободном тексте сохраняем более строгий поиск.
                if (leftStart == 0 &&
                    formEnd + rightLength == text.Length &&
                    after.AsSpan().IsWhiteSpace())
                {
                    left = _mixedBefore.Match(before);

                    if (left.Success && !before.AsSpan(0, left.Index).IsWhiteSpace())
                    {
                        left = Match.Empty;
                    }
                }

                if (!left.Success &&
                    leftStart == 0 &&
                    formEnd + rightLength == text.Length &&
                    before.AsSpan().IsWhiteSpace())
                {
                    right = _mixedAfter.Match(after.TrimEnd());
                }

                if (!left.Success && !right.Success)
                {
                    left = _upperBefore.Match(before);
                    right = _upperAfter.Match(after);

                    boundedUpperName = true;
                }
            }

            bool leftValid = left.Success &&
                (left.Index > 0 || leftStart == 0 || !IsWordCharacter(text.Value[leftStart - 1]));

            bool rightValid = right.Success &&
                (formEnd + right.Length == text.Length ||
                 !IsWordCharacter(text.Value[formEnd + right.Length]));

            if (boundedUpperName && leftValid &&
                _upperTokenBefore.IsMatch(before.AsSpan(0, left.Index)))
            {
                // Не принимаем хвост длинной прописной последовательности за полное название.
                leftValid = false;
            }

            // Два названия по обе стороны одной формы без структурной границы
            // неоднозначны. Не объединяем соседние организации в одну находку.
            if (leftValid == rightValid)
            {
                continue;
            }

            int start = form.Index;
            int end = formEnd;

            if (leftValid)
            {
                start = leftStart + left.Index;
            }
            else
            {
                end += right.Length;
            }

            if (starts.Add(start))
            {
                AddFinding(
                    text,
                    findings,
                    start,
                    end - start,
                    EntityCategory.Organization);
            }
        }

        return starts;
    }

    /// <summary>
    /// Не позволяет принять искусственную границу ограниченного контекста за начало или конец слова.
    /// </summary>
    private static bool IsWordCharacter(char character)
    {
        return char.IsLetterOrDigit(character) || character is '_' or '-';
    }

    /// <summary>
    /// Выделяет значение из именованной группы, проверяет контекст и добавляет находку без подписи поля.
    /// </summary>
    private static void AddMatches(
        SourceText text,
        List<Finding> findings,
        Regex pattern,
        EntityCategory category,
        CancellationToken cancellationToken,
        HashSet<int>? legalStarts = null)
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

            // Точная правовая форма с названием уже найдена. Широкое контекстное
            // правило подписанного поля не должно добавлять дубликат или включать реквизиты.
            if (category == EntityCategory.Organization &&
                (_bareLegalFormPattern.IsMatch(candidate) ||
                 legalStarts?.Contains(value.Index) is true))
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

    /// <summary>
    /// Определяет, может ли детектор вернуть находку выбранной категории.
    /// </summary>
    bool TextScanner.ICategorized.Supports(EntityCategory category)
    {
        // Пропускаем весь поиск, если пользователь исключил все категории детектора.
        return category is EntityCategory.Person or
            EntityCategory.Organization or
            EntityCategory.Address;
    }
}
