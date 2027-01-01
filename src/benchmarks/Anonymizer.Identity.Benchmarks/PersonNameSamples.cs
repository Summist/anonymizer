namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Содержит синтетические наборы входных значений для замера нормализации ФИО и ожидаемые результаты.
/// </summary>
internal static class PersonNameSamples
{
    /// <summary>Идентификатор набора с отсутствующим значением (<see langword="null"/>).</summary>
    internal const string Null = "null";

    /// <summary>Идентификатор набора с пустой строкой.</summary>
    internal const string Empty = "empty";

    /// <summary>Идентификатор набора со строкой только из обычных пробелов.</summary>
    internal const string SpacesOnly = "spaces-only";

    /// <summary>Идентификатор набора с коротким именем без пробелов.</summary>
    internal const string ShortName = "short-name";

    /// <summary>Идентификатор набора с обычным именем длиной 5–10 символов.</summary>
    internal const string RegularName = "regular-name";

    /// <summary>Идентификатор набора с двойным именем и одним пробелом.</summary>
    internal const string DoubleName = "double-name";

    /// <summary>Идентификатор набора с именем и пробелами по краям.</summary>
    internal const string EdgeSpaces = "edge-spaces";

    /// <summary>Идентификатор набора с несколькими повторяющимися пробелами внутри.</summary>
    internal const string RepeatedSpaces = "repeated-spaces";

    /// <summary>Идентификатор набора с несколькими участками повторяющихся пробелов.</summary>
    internal const string MultipleRuns = "multiple-runs";

    /// <summary>Идентификатор набора с дефисом в имени.</summary>
    internal const string Hyphen = "hyphen";

    /// <summary>Идентификатор набора с апострофом в фамилии.</summary>
    internal const string Apostrophe = "apostrophe";

    /// <summary>Идентификатор набора с буквами Unicode в разном регистре.</summary>
    internal const string UnicodeLetters = "unicode-letters";

    /// <summary>Идентификатор набора с табуляцией внутри значения.</summary>
    internal const string InternalTab = "internal-tab";

    /// <summary>Идентификатор набора со строкой около 100 символов.</summary>
    internal const string NearHundredChars = "near-100-chars";

    /// <summary>Идентификатор набора со строкой длиннее 100 символов и лишними пробелами.</summary>
    internal const string OverHundredChars = "over-100-chars";

    /// <summary>
    /// Возвращает идентификаторы всех наборов в порядке, в котором они перечислены в отчёте.
    /// </summary>
    internal static readonly string[] Names =
    [
        Null,
        Empty,
        SpacesOnly,
        ShortName,
        RegularName,
        DoubleName,
        EdgeSpaces,
        RepeatedSpaces,
        MultipleRuns,
        Hyphen,
        Apostrophe,
        UnicodeLetters,
        InternalTab,
        NearHundredChars,
        OverHundredChars,
    ];

    /// <summary>
    /// Возвращает исходное значение набора и ожидаемый результат его нормализации.
    /// </summary>
    /// <param name="name">Идентификатор синтетического набора.</param>
    /// <returns>Пару из исходного значения и ожидаемой нормализованной строки.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Идентификатор набора неизвестен.</exception>
    internal static (string? Input, string Expected) Resolve(string name)
    {
        // Для длинных строк генерируем повторяющиеся синтетические имена, чтобы явно зафиксировать длину входа и выхода.
        return name switch
        {
            Null => (null, string.Empty),
            Empty => (string.Empty, string.Empty),
            SpacesOnly => ("     ", string.Empty),
            ShortName => ("Ян", "Ян"),
            RegularName => ("Алексей", "Алексей"),
            DoubleName => ("Анна Мария", "Анна Мария"),
            EdgeSpaces => ("  Мария  ", "Мария"),
            RepeatedSpaces => ("Иван    Петрович", "Иван Петрович"),
            MultipleRuns => ("   Анна    Мария     Луиза   ", "Анна Мария Луиза"),
            Hyphen => ("Анна-Мария", "Анна-Мария"),
            Apostrophe => ("О'Нил", "О'Нил"),
            UnicodeLetters => ("Ægir Þór", "Ægir Þór"),
            InternalTab => ("Иван\tПетрович", "Иван\tПетрович"),
            NearHundredChars => (
                string.Join(
                    " ",
                    Enumerable.Repeat(
                        "Анна-Мария",
                        9)),
                string.Join(
                    " ",
                    Enumerable.Repeat(
                        "Анна-Мария",
                        9))),
            OverHundredChars => (
                "  " + string.Join(
                    "   ",
                    Enumerable.Repeat(
                        "Александр",
                        12)) + "  ",
                string.Join(
                    " ",
                    Enumerable.Repeat(
                        "Александр",
                        12))),
            _ => throw new ArgumentOutOfRangeException(
                nameof(name),
                name,
                "Неизвестный набор входных данных."),
        };
    }
}
