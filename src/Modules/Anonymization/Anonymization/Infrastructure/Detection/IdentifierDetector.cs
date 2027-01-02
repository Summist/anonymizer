using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Находит российские идентификаторы граждан и организаций, проверяя контрольные цифры.
/// </summary>
internal sealed class IdentifierDetector : RegexEntityDetector, TextScanner.ICategorized
{
    /// <summary>
    /// Цифровые кандидаты для проверки контрольных разрядов.
    /// </summary>
    private static readonly Regex _numberPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:[0-9]{3}[- \u00A0][0-9]{3}[- \u00A0][0-9]{3}[- \u00A0][0-9]{2}|[0-9]{10,15})(?![\p{L}\p{N}_])");

    /// <summary>
    /// Подписанные реквизиты организаций.
    /// </summary>
    private static readonly Regex _organizationCodePattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?<kind>КПП|KPP|ОКПО|OKPO|ОКТМО|OKTMO)(?![\p{L}\p{N}_])[ \t\u00A0]{0,8}(?:[:=№][ \t\u00A0]{0,8})?(?<value>[0-9A-Z]{8,11})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Проверяет цифровые идентификаторы и подписанные реквизиты организаций.
    /// </summary>
    protected override void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        DetectNumbers(
            text,
            findings,
            cancellationToken);

        DetectOrganizationCodes(
            text,
            findings,
            cancellationToken);
    }

    /// <summary>
    /// Определяет категорию номера по длине и контрольным цифрам.
    /// </summary>
    private static void DetectNumbers(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        Span<int> buffer = stackalloc int[15];

        foreach (Match match in _numberPattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            int count = 0;

            foreach (char character in match.ValueSpan)
            {
                if (char.IsAsciiDigit(character))
                {
                    buffer[count++] = character - '0';
                }
            }

            ReadOnlySpan<int> digits = buffer[..count];

            if (!HasDifferentDigits(digits))
            {
                continue;
            }

            EntityCategory? category = GetCategory(digits);

            if (category is null)
            {
                continue;
            }

            AddFinding(
                text,
                findings,
                match.Index,
                match.Length,
                category.Value);
        }
    }

    /// <summary>
    /// Сопоставляет допустимую длину номера с соответствующим алгоритмом.
    /// </summary>
    private static EntityCategory? GetCategory(ReadOnlySpan<int> digits)
    {
        switch (digits.Length)
        {
            case 10:
                if (HasInnChecksum(digits))
                {
                    return EntityCategory.Inn;
                }

                break;
            case 11:
                if (HasSnilsChecksum(digits))
                {
                    return EntityCategory.Snils;
                }

                break;
            case 12:
                if (HasInnChecksum(digits))
                {
                    return EntityCategory.Inn;
                }

                break;
            case 13:
                if (digits[0] is 1 or 5 && HasRegistrationChecksum(
                    digits,
                    11))
                {
                    return EntityCategory.Ogrn;
                }

                break;
            case 15:
                if (digits[0] == 3 && HasRegistrationChecksum(
                    digits,
                    13))
                {
                    return EntityCategory.Ogrnip;
                }

                break;
        }

        return null;
    }

    /// <summary>
    /// Отбрасывает последовательности из одинаковых цифр, включая пустые заполнители.
    /// </summary>
    private static bool HasDifferentDigits(ReadOnlySpan<int> digits)
    {
        foreach (int digit in digits)
        {
            if (digit != digits[0])
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Проверяет одну контрольную цифру ИНН организации или две цифры ИНН человека.
    /// </summary>
    private static bool HasInnChecksum(ReadOnlySpan<int> digits)
    {
        if (digits.Length == 10)
        {
            return GetInnChecksum(
                digits,
                [2, 4, 10, 3, 5, 9, 4, 6, 8]) == digits[9];
        }

        return GetInnChecksum(
            digits,
            [7, 2, 4, 10, 3, 5, 9, 4, 6, 8]) == digits[10]
            && GetInnChecksum(
                digits,
                [3, 7, 2, 4, 10, 3, 5, 9, 4, 6, 8]) == digits[11];
    }

    /// <summary>
    /// Вычисляет контрольную цифру по взвешенной сумме для ИНН.
    /// </summary>
    private static int GetInnChecksum(
        ReadOnlySpan<int> digits,
        ReadOnlySpan<int> weights)
    {
        int sum = 0;

        for (int index = 0; index < weights.Length; index++)
        {
            sum += digits[index] * weights[index];
        }

        return sum % 11 % 10;
    }

    /// <summary>
    /// Проверяет две контрольные цифры СНИЛС, не меняя исходные координаты.
    /// </summary>
    private static bool HasSnilsChecksum(ReadOnlySpan<int> digits)
    {
        int sum = 0;

        for (int index = 0; index < 9; index++)
        {
            sum += digits[index] * (9 - index);
        }

        int checksum = sum % 101;

        if (checksum == 100)
        {
            checksum = 0;
        }

        return checksum == digits[9] * 10 + digits[10];
    }

    /// <summary>
    /// Проверяет последний разряд ОГРН или ОГРНИП без преобразования длинного номера в число.
    /// </summary>
    private static bool HasRegistrationChecksum(
        ReadOnlySpan<int> digits,
        int divisor)
    {
        int remainder = 0;

        for (int index = 0; index < digits.Length - 1; index++)
        {
            remainder = (remainder * 10 + digits[index]) % divisor;
        }

        return remainder % 10 == digits[^1];
    }

    /// <summary>
    /// Ищет организационные коды только в явно подписанном контексте.
    /// </summary>
    private static void DetectOrganizationCodes(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        foreach (Match match in _organizationCodePattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            if (!IsOrganizationCode(
                match.Groups["kind"].ValueSpan,
                value.ValueSpan))
            {
                continue;
            }

            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                EntityCategory.OrgCode);
        }
    }

    /// <summary>
    /// Проверяет формат конкретного организационного кода с учётом подписи.
    /// </summary>
    private static bool IsOrganizationCode(
        ReadOnlySpan<char> kind,
        ReadOnlySpan<char> value)
    {
        if (kind.Equals(
            "КПП",
            StringComparison.OrdinalIgnoreCase)
            || kind.Equals(
                "KPP",
                StringComparison.OrdinalIgnoreCase))
        {
            return value.Length == 9
                && IsDigits(value[..4])
                && char.IsAsciiLetterOrDigit(value[4])
                && char.IsAsciiLetterOrDigit(value[5])
                && IsDigits(value[6..]);
        }

        if (!IsDigits(value) || !ContainsNonzeroDigit(value))
        {
            return false;
        }

        if (kind.Equals(
            "ОКПО",
            StringComparison.OrdinalIgnoreCase)
            || kind.Equals(
                "OKPO",
                StringComparison.OrdinalIgnoreCase))
        {
            return value.Length is 8 or 10 && HasOkpoChecksum(value);
        }

        return value.Length is 8 or 11;
    }

    /// <summary>
    /// Проверяет первичную и повторную взвешенную сумму ОКПО.
    /// </summary>
    private static bool HasOkpoChecksum(ReadOnlySpan<char> value)
    {
        int checksum = GetOkpoChecksum(
            value,
            1);

        if (checksum == 10)
        {
            checksum = GetOkpoChecksum(
                value,
                3);
        }

        if (checksum == 10)
        {
            checksum = 0;
        }

        return checksum == value[^1] - '0';
    }

    /// <summary>
    /// Вычисляет контрольный разряд ОКПО с указанным начальным весом.
    /// </summary>
    private static int GetOkpoChecksum(
        ReadOnlySpan<char> value,
        int initialWeight)
    {
        int sum = 0;

        for (int index = 0; index < value.Length - 1; index++)
        {
            int weight = (initialWeight - 1 + index) % 10 + 1;

            sum += (value[index] - '0') * weight;
        }

        return sum % 11;
    }

    /// <summary>
    /// Проверяет, что код состоит только из ASCII-цифр.
    /// </summary>
    private static bool IsDigits(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Отбрасывает полностью нулевые организационные коды.
    /// </summary>
    private static bool ContainsNonzeroDigit(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (character != '0')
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
        return category is EntityCategory.Inn or
            EntityCategory.Snils or
            EntityCategory.Ogrn or
            EntityCategory.Ogrnip or
            EntityCategory.OrgCode;
    }
}
