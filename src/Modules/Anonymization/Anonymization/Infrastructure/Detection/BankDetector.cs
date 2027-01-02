using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Находит банковские счета, идентификаторы банков и номера платёжных карт.
/// </summary>
internal sealed class BankDetector : RegexEntityDetector, TextScanner.ICategorized
{
    // Без подписи девять и двадцать цифр не позволяют надёжно отличить реквизиты от обычного числа.
    /// <summary>
    /// Правило подписанного банковского идентификационного кода.
    /// </summary>
    private static readonly Regex _bikPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:БИК|BIK)(?![\p{L}\p{N}_])[ \t\u00A0]{0,8}(?:[:=№][ \t\u00A0]{0,8})?(?<value>[0-9]{9})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Правило подписанного банковского счёта.
    /// </summary>
    private static readonly Regex _accountPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:расч[её]тный[ \t\u00A0]{1,8}сч[её]т|корреспондентский[ \t\u00A0]{1,8}сч[её]т|банковский[ \t\u00A0]{1,8}сч[её]т|[рк][ \t]{0,2}/[ \t]{0,2}с|сч[её]т|bank account|account number)(?![\p{L}\p{N}_])[ \t\u00A0]{0,8}(?:[:=№][ \t\u00A0]{0,8})?(?<value>[0-9]{20})(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Допустимые форматы номера платёжной карты.
    /// </summary>
    private static readonly Regex _cardPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?<![0-9][- \u00A0])(?:[0-9]{4}[- \u00A0][0-9]{6}[- \u00A0][0-9]{5}|[0-9]{4}(?:[- \u00A0][0-9]{4}){3}(?:[- \u00A0][0-9]{3})?|[0-9]{13,19})(?![\p{L}\p{N}_]|[- \u00A0][0-9])");

    /// <summary>
    /// Контекстная подпись номера карты.
    /// </summary>
    private static readonly Regex _cardContextPattern = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:номер[ \t\u00A0]{1,8}карты|банковская[ \t\u00A0]{1,8}карта|карта|card number|card|PAN)(?![\p{L}\p{N}_])[ \t\u00A0]{0,8}(?:[:=№][ \t\u00A0]{0,8})?\z",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Проверяет контекст банковских реквизитов и контрольный разряд карт.
    /// </summary>
    protected override void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        DetectLabeledNumber(
            text,
            findings,
            _bikPattern,
            EntityCategory.Bik,
            cancellationToken);

        DetectLabeledNumber(
            text,
            findings,
            _accountPattern,
            EntityCategory.BankAccount,
            cancellationToken);

        DetectCards(
            text,
            findings,
            cancellationToken);
    }

    /// <summary>
    /// Возвращает подписанный номер без нулевых заполнителей и без текста подписи.
    /// </summary>
    private static void DetectLabeledNumber(
        SourceText text,
        List<Finding> findings,
        Regex pattern,
        EntityCategory category,
        CancellationToken cancellationToken)
    {
        foreach (Match match in pattern.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            if (value.ValueSpan.IndexOfAnyExcept('0') < 0)
            {
                continue;
            }

            // Проверка счета по банковскому ключу требует достоверной связи с БИК.
            // Здесь фиксируем кандидата по форме и подписи, не подтверждая существование реквизита.
            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                category);
        }
    }

    /// <summary>
    /// Ищет распространённые форматы карт и проверяет контрольный разряд.
    /// </summary>
    private static void DetectCards(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        Span<int> buffer = stackalloc int[19];

        foreach (Match match in _cardPattern.Matches(text.Value))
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

            if (!HasLuhnChecksum(digits))
            {
                continue;
            }

            if (!IsCommonCard(digits) && !HasCardContext(
                text.Value,
                match.Index))
            {
                continue;
            }

            AddFinding(
                text,
                findings,
                match.Index,
                match.Length,
                EntityCategory.BankCard);
        }
    }

    /// <summary>
    /// Разрешает карты распространённой длины без подписи, прочие — только с контекстом.
    /// </summary>
    private static bool IsCommonCard(ReadOnlySpan<int> digits)
    {
        if (digits.Length == 16 && digits[0] is >= 2 and <= 6)
        {
            return true;
        }

        return digits.Length == 15
            && digits[0] == 3
            && digits[1] is 4 or 7;
    }

    /// <summary>
    /// Ищет подпись непосредственно перед номером, ограничивая размер контекста.
    /// </summary>
    private static bool HasCardContext(
        string text,
        int start)
    {
        const int maxContext = 80;

        int left = Math.Max(
            0,
            start - maxContext);

        return _cardContextPattern.IsMatch(text.AsSpan(
            left,
            start - left));
    }

    /// <summary>
    /// Проверяет алгоритмом Луна контрольный разряд и исключает повторяющиеся цифры.
    /// </summary>
    private static bool HasLuhnChecksum(ReadOnlySpan<int> digits)
    {
        int sum = 0;
        bool doubleDigit = false;
        bool hasDifferentDigits = false;

        for (int index = digits.Length - 1; index >= 0; index--)
        {
            int digit = digits[index];

            hasDifferentDigits |= digit != digits[0];

            if (doubleDigit)
            {
                digit *= 2;

                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleDigit = !doubleDigit;
        }

        return hasDifferentDigits && sum % 10 == 0;
    }

    /// <summary>
    /// Определяет, может ли детектор вернуть находку выбранной категории.
    /// </summary>
    bool TextScanner.ICategorized.Supports(EntityCategory category)
    {
        // Пропускаем весь поиск, если пользователь исключил все категории детектора.
        return category is EntityCategory.Bik or
            EntityCategory.BankAccount or
            EntityCategory.BankCard;
    }
}
