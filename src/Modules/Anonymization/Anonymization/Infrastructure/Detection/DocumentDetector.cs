using System.Globalization;
using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Ищет даты и номера документов, транспортных средств и объектов недвижимости.
/// </summary>
internal sealed class DocumentDetector : RegexEntityDetector, TextScanner.ICategorized
{
    /// <summary>
    /// Максимальный отступ для проверки подписи даты рождения.
    /// </summary>
    private const int BirthContextLength = 64;

    /// <summary>
    /// Формат календарной даты с названием месяца.
    /// </summary>
    private const string WrittenDateFormat = "d MMMM yyyy";

    /// <summary>
    /// Допустимые форматы цифровой календарной даты.
    /// </summary>
    private static readonly string[] _dateFormats =
    [
        "d.M.yyyy",
        "d/M/yyyy",
        "d-M-yyyy",
        "yyyy-M-d"
    ];

    /// <summary>
    /// Кандидаты числовых календарных дат.
    /// </summary>
    private static readonly Regex _datePattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?<![0-9][./:-])(?<value>[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}|[0-9]{1,2}(?<separator>[./-])[0-9]{1,2}\k<separator>[0-9]{4}|[0-9]{1,2}[ \t]{1,4}(?:января|февраля|марта|апреля|мая|июня|июля|августа|сентября|октября|ноября|декабря)[ \t]{1,4}[0-9]{4})(?![\p{L}\p{N}_]|[./:-][0-9])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстные подписи даты рождения.
    /// </summary>
    private static readonly Regex _birthContextPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:дата[ \t]{1,4}рождения|д\.[ \t]{0,4}р\.|родил(?:ся|ась)|date[ \t]{1,4}of[ \t]{1,4}birth|birth[ \t]{1,4}date|dob)(?:[ \t]{0,4}[:=])?[ \t]{0,8}\z",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстное правило российских паспортных реквизитов.
    /// </summary>
    private static readonly Regex _passportPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:паспорт(?:а|ные[ \t]{1,4}данные)?(?:[ \t]{1,4}(?:РФ|гражданина[ \t]{1,4}РФ))?|passport)(?:[ \t]{0,4}[:№#]|[ \t]{1,4})[ \t]{0,4}(?:(?:серия|series)[ \t]{0,4}[:=]?[ \t]{0,4})?(?<value>[0-9]{2}[ \t]{0,2}[0-9]{2}[ \t]{0,4}(?:(?:номер|№|number)[ \t]{0,4}[:=]?[ \t]{0,4})?[0-9]{6})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстное правило номера документа.
    /// </summary>
    private static readonly Regex _documentPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:(?:номер[ \t]{1,4}документа|document[ \t]{1,4}number)(?:[ \t]{0,4}[:=№#][ \t]{0,4}|[ \t]{1,6})|(?:договор|контракт|полис|свидетельство|удостоверение|contract|policy)[ \t]{0,4}(?:№|#|номер|number)[ \t]{0,4}[:=]?[ \t]{0,4})(?<value>[\p{L}0-9][\p{L}0-9/-]{0,39})(?![\p{L}\p{N}_/-]|[.][0-9])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Формат российского государственного регистрационного номера.
    /// </summary>
    private static readonly Regex _platePattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?<value>[АВЕКМНОРСТУХABEKMHOPCTYX][ \t]{0,2}[0-9]{3}[ \t]{0,2}[АВЕКМНОРСТУХABEKMHOPCTYX]{2}[ \t]{0,2}[0-9]{2,3})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстное правило VIN.
    /// </summary>
    private static readonly Regex _vinPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:vin|вин)(?:[ \t]{0,4}[:=№#][ \t]{0,4}|[ \t]{1,6})(?<value>[A-HJ-NPR-Z0-9]{13}[0-9]{4})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Формат кадастрового номера.
    /// </summary>
    private static readonly Regex _cadastralPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?<![0-9]:)(?<value>[0-9]{2}:[0-9]{2}:[0-9]{6,7}:[0-9]{1,12})(?![\p{L}\p{N}_]|:[0-9])");

    /// <summary>
    /// Добавляет находки, соответствующие правилам отдельных категорий.
    /// </summary>
    protected override void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        DetectDates(
            text,
            findings,
            cancellationToken);

        DetectValues(
            text,
            findings,
            _passportPattern,
            EntityCategory.Passport,
            cancellationToken);

        DetectValues(
            text,
            findings,
            _documentPattern,
            EntityCategory.DocumentNumber,
            cancellationToken);

        DetectValues(
            text,
            findings,
            _platePattern,
            EntityCategory.Vehicle,
            cancellationToken);

        DetectValues(
            text,
            findings,
            _vinPattern,
            EntityCategory.Vehicle,
            cancellationToken);

        DetectValues(
            text,
            findings,
            _cadastralPattern,
            EntityCategory.Cadastral,
            cancellationToken);
    }

    /// <summary>
    /// Проверяет календарную дату и отделяет дату рождения по ближайшей метке.
    /// </summary>
    private static void DetectDates(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (Match match in _datePattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            // Форма регулярного выражения не гарантирует, что день существует в соответствующем месяце.
            if (!IsValidDate(value.ValueSpan))
            {
                continue;
            }

            // Проверяем только непосредственно предшествующий контекст, не весь абзац.
            int contextStart = Math.Max(
                0,
                value.Index - BirthContextLength);

            ReadOnlySpan<char> context = text.Value.AsSpan(
                contextStart,
                value.Index - contextStart);

            EntityCategory category = EntityCategory.Date;

            if (_birthContextPattern.IsMatch(context))
            {
                category = EntityCategory.DateOfBirth;
            }

            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                category);
        }
    }

    /// <summary>
    /// Проверяет цифровые и русские текстовые даты без зависимости от культуры процесса.
    /// </summary>
    private static bool IsValidDate(ReadOnlySpan<char> value)
    {
        if (DateOnly.TryParseExact(
            value,
            _dateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _))
        {
            return true;
        }

        return DateOnly.TryParseExact(
            value,
            WrittenDateFormat,
            CultureInfo.GetCultureInfo("ru-RU"),
            DateTimeStyles.AllowInnerWhite,
            out _);
    }

    /// <summary>
    /// Добавляет значение совпадения без служебной метки, сохраняя исходные координаты.
    /// </summary>
    private static void DetectValues(
        SourceText text,
        List<Finding> findings,
        Regex pattern,
        EntityCategory category,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (Match match in pattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            // Упоминание документа без цифровой части не является его номером.
            if (!ContainsDigit(value.ValueSpan))
            {
                continue;
            }

            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                category);
        }
    }

    /// <summary>
    /// Проверяет наличие хотя бы одной цифры ASCII в найденном значении.
    /// </summary>
    private static bool ContainsDigit(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (char.IsAsciiDigit(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Определяет, может ли детектор вернуть находку выбранной категории.
    /// </summary>
    bool TextScanner.ICategorized.Supports(EntityCategory category)
    {
        // Пропускаем весь поиск, если пользователь исключил все категории детектора.
        return category is EntityCategory.Passport or
            EntityCategory.DocumentNumber or
            EntityCategory.Vehicle or
            EntityCategory.Cadastral or
            EntityCategory.Date or
            EntityCategory.DateOfBirth;
    }
}
