using Anonymizer.Identity.Domain.Users.Rules;

using Xunit;

namespace Anonymizer.Identity.Tests.Domain;

/// <summary>
/// Проверяет нормализацию обязательного и необязательного ФИО: удаление краевых пробельных символов,
/// схлопывание повторяющихся обычных пробелов и сохранение остальных символов без валидации.
/// </summary>
public sealed class PersonNameRulesTests
{
    /// <summary>
    /// Проверяет, что отсутствующее, пустое или состоящее только из пробельных символов значение
    /// нормализуется в пустую строку.
    /// </summary>
    /// <param name="value">Отсутствующее или пробельное значение.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("     ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    [InlineData("\u0085")]
    [InlineData(" \t\r\n\u00A0\u2003\u3000 ")]
    public void Normalize_MissingOrWhitespaceValue_ReturnsEmptyString(string? value)
    {
        // Для null и любого набора пробельных символов результат — не null, а пустая строка.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(string.Empty, normalized);
        Assert.NotNull(normalized);
    }

    /// <summary>
    /// Проверяет, что краевые пробельные символы удаляются по правилам <see cref="string.Trim()"/>,
    /// включая табуляцию, переводы строк и необычные пробельные символы Unicode.
    /// </summary>
    /// <param name="value">Значение с пробельными символами по краям.</param>
    /// <param name="expected">Ожидаемое значение без краевых пробельных символов.</param>
    [Theory]
    [InlineData("  Иван  ", "Иван")]
    [InlineData("\tИван\t", "Иван")]
    [InlineData("\r\nИван\r\n", "Иван")]
    [InlineData("\u00A0Иван\u00A0", "Иван")]
    [InlineData("\u2003Иван\u3000", "Иван")]
    [InlineData(" \t\r\n\u00A0Иван\u3000\u2003\r\n\t ", "Иван")]
    public void Normalize_EdgeWhitespace_TrimsAllUnicodeWhitespace(
        string value,
        string expected)
    {
        // Краевые пробелы удаляются целиком, даже если это не обычный пробел, а табуляция или пробел Unicode.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что несколько подряд идущих обычных пробелов внутри значения схлопываются до одного.
    /// </summary>
    /// <param name="value">Значение с повторяющимися обычными пробелами внутри.</param>
    /// <param name="expected">Ожидаемое значение с одним пробелом между словами.</param>
    [Theory]
    [InlineData("Иван  Петрович", "Иван Петрович")]
    [InlineData("Иван     Петрович", "Иван Петрович")]
    [InlineData("Анна  Мария", "Анна Мария")]
    public void Normalize_RepeatedOrdinarySpacesInMiddle_CollapsesToSingleSpace(
        string value,
        string expected)
    {
        // Внутри строки схлопываются только последовательности обычного пробела U+0020.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что повторяющиеся пробелы схлопываются в каждом участке строки, а краевые пробелы удаляются.
    /// </summary>
    /// <param name="value">Значение с несколькими участками повторяющихся пробелов.</param>
    /// <param name="expected">Ожидаемое нормализованное значение.</param>
    [Theory]
    [InlineData("   Иван    Петрович     Сидорович   ", "Иван Петрович Сидорович")]
    [InlineData("Анна  Мария   Луиза", "Анна Мария Луиза")]
    public void Normalize_MultipleSpaceRuns_CollapsesEveryRun(
        string value,
        string expected)
    {
        // Каждый участок повторяющихся пробелов заменяется одним пробелом независимо от соседних слов.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что уже нормализованные значения, включая короткие имена и двойные имена с одним пробелом,
    /// возвращаются без изменений.
    /// </summary>
    /// <param name="value">Уже нормализованное значение.</param>
    [Theory]
    [InlineData("Ян")]
    [InlineData("Алексей")]
    [InlineData("Анна Мария")]
    [InlineData("John Smith")]
    [InlineData("Иван Петрович Сидорович")]
    public void Normalize_AlreadyNormalizedValue_ReturnsSameContent(string value)
    {
        // Корректное значение не должно терять или добавлять символы.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(value, normalized);
    }

    /// <summary>
    /// Проверяет, что дефис и апостроф сохраняются, а окружающие их повторяющиеся пробелы схлопываются.
    /// </summary>
    /// <param name="value">Значение с дефисом или апострофом.</param>
    /// <param name="expected">Ожидаемое нормализованное значение.</param>
    [Theory]
    [InlineData("Анна-Мария", "Анна-Мария")]
    [InlineData("О'Нил", "О'Нил")]
    [InlineData("  Анна-Мария   О'Нил  ", "Анна-Мария О'Нил")]
    [InlineData("Жан-Поль   О'Брайен", "Жан-Поль О'Брайен")]
    public void Normalize_HyphenAndApostrophe_PreservesPunctuation(
        string value,
        string expected)
    {
        // Дефис и апостроф не являются пробельными символами и переносятся в результат как есть.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что буквы Unicode и регистр сохраняются, а повторяющиеся пробелы между ними схлопываются.
    /// </summary>
    /// <param name="value">Значение с буквами Unicode в разном регистре.</param>
    /// <param name="expected">Ожидаемое нормализованное значение с тем же регистром.</param>
    [Theory]
    [InlineData("иВаН пЕтРович", "иВаН пЕтРович")]
    [InlineData("  Ægir   Þór  ", "Ægir Þór")]
    [InlineData("  Мария   Тереза  ", "Мария Тереза")]
    [InlineData("李   小龍", "李 小龍")]
    public void Normalize_UnicodeLettersAndCase_PreservesLettersAndCase(
        string value,
        string expected)
    {
        // Нормализация не меняет регистр и не ограничивает алфавит: это задача отдельной проверки допустимых символов.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что внутренние табуляции и управляющие символы не маскируются и не удаляются,
    /// а повторяющиеся обычные пробелы рядом с ними схлопываются.
    /// </summary>
    /// <param name="value">Значение с внутренним табулем или управляющим символом.</param>
    /// <param name="expected">Ожидаемое значение с сохранённым необычным символом.</param>
    [Theory]
    [InlineData("Иван\tПетрович", "Иван\tПетрович")]
    [InlineData("Иван  \t  Петрович", "Иван \t Петрович")]
    [InlineData("Иван\r\nПетрович", "Иван\r\nПетрович")]
    [InlineData("Иван\u0007Петрович", "Иван\u0007Петрович")]
    [InlineData("Иван  \u0007  Петрович", "Иван \u0007 Петрович")]
    public void Normalize_InternalTabAndControlCharacters_PreservesNonSpaceCharacters(
        string value,
        string expected)
    {
        // Заменяется только последовательность обычных пробелов; табуляция, переводы строк и управляющие символы остаются.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что внутренние необычные пробельные символы Unicode не схлопываются и не заменяются обычным пробелом.
    /// </summary>
    /// <param name="value">Значение с внутренним пробельным символом, отличным от обычного пробела.</param>
    /// <param name="expected">Ожидаемое значение с сохранённым необычным пробелом.</param>
    [Theory]
    [InlineData("Иван\u00A0Петрович", "Иван\u00A0Петрович")]
    [InlineData("Иван\u00A0\u00A0Петрович", "Иван\u00A0\u00A0Петрович")]
    [InlineData("Иван  \u00A0  Петрович", "Иван \u00A0 Петрович")]
    [InlineData("Иван\u2003\u2003Петрович", "Иван\u2003\u2003Петрович")]
    public void Normalize_InternalNonOrdinaryWhitespace_PreservesItAndCollapsesOnlySpaces(
        string value,
        string expected)
    {
        // Неразрывный и другие необычные пробелы внутри строки сохраняются; схлопываются только окружающие обычные пробелы.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(expected, normalized);
    }

    /// <summary>
    /// Проверяет, что управляющие символы, не являющиеся пробельными, не удаляются даже по краям значения.
    /// </summary>
    /// <param name="value">Значение с управляющим символом по краю.</param>
    [Theory]
    [InlineData("\u0007Иван")]
    [InlineData("Иван\u0000")]
    public void Normalize_NonWhitespaceControlCharactersAtEdges_PreservesThem(string value)
    {
        // string.Trim() удаляет только пробельные символы, поэтому управляющие символы по краям остаются для проверки допустимости.
        string normalized = PersonNameRules.Normalize(value);

        Assert.Equal(value, normalized);
    }

    /// <summary>
    /// Проверяет, что нормализация не ограничивает длину: значения длиной 100 и более символов
    /// обрабатываются целиком, а ограничение длины остаётся задачей валидации.
    /// </summary>
    [Fact]
    public void Normalize_ValuesAroundAndAboveMaxLength_NormalizesWithoutTruncation()
    {
        // Строка ровно в предел остаётся прежней, а более длинная строка не обрезается и не отклоняется.
        string atLimit = new string(
            'а',
            PersonNameRules.MaxLength);
        string aboveLimit = new string(
            'б',
            PersonNameRules.MaxLength + 25);

        Assert.Equal(atLimit, PersonNameRules.Normalize(atLimit));
        Assert.Equal(aboveLimit, PersonNameRules.Normalize(aboveLimit));

        // Повторяющиеся пробелы в длинной строке схлопываются, а длина результата по-прежнему превышает предел.
        string spacedAboveLimit = new string(
            'в',
            PersonNameRules.MaxLength - 10)
            + "     "
            + new string(
                'г',
                30);
        string expected = new string(
            'в',
            PersonNameRules.MaxLength - 10)
            + " "
            + new string(
                'г',
                30);

        Assert.True(expected.Length > PersonNameRules.MaxLength);
        Assert.Equal(expected, PersonNameRules.Normalize(spacedAboveLimit));
        Assert.False(PersonNameRules.IsValidRequired(expected));
    }

    /// <summary>
    /// Проверяет, что отсутствующее, пустое или пробельное отчество нормализуется в <see langword="null"/>.
    /// </summary>
    /// <param name="value">Отсутствующее или пробельное значение отчества.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("\u00A0\u2003\u3000")]
    public void NormalizeOptional_MissingOrWhitespaceValue_ReturnsNull(string? value)
    {
        // Необязательное отчество без значимых символов представляется отсутствием значения.
        string? normalized = PersonNameRules.NormalizeOptional(value);

        Assert.Null(normalized);
    }

    /// <summary>
    /// Проверяет, что заданное отчество нормализуется по тем же правилам, что и обязательное значение.
    /// </summary>
    /// <param name="value">Заданное значение отчества.</param>
    /// <param name="expected">Ожидаемое нормализованное значение.</param>
    [Theory]
    [InlineData("  Иван   Иванович ", "Иван Иванович")]
    [InlineData("\tПетрович\u00A0", "Петрович")]
    [InlineData("Сергеевич", "Сергеевич")]
    [InlineData("иВаН   иВаНоВиЧ", "иВаН иВаНоВиЧ")]
    [InlineData("  Иван  \t  Иванович ", "Иван \t Иванович")]
    public void NormalizeOptional_PresentValue_ReturnsNormalizedValue(
        string value,
        string expected)
    {
        // После проверки на отсутствие значимых символов применяются те же правила схлопывания пробелов и сохранения регистра.
        string? normalized = PersonNameRules.NormalizeOptional(value);

        Assert.Equal(expected, normalized);
    }
}
