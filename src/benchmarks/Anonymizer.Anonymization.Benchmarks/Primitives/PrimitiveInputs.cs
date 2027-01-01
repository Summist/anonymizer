using System.Text;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Готовит детерминированные синтетические входы для замеров доменных примитивов и последовательностей.
/// </summary>
/// <remarks>
/// Все строки и координаты вымышлены и не содержат реальных документов или персональных данных.<br/>
/// Большие массивы создаются один раз вне измеряемого кода; содержимое массивов не изменяется бенчмарками.
/// </remarks>
internal static class PrimitiveInputs
{
    /// <summary>
    /// Фиксированное начальное значение детерминированного генератора.
    /// </summary>
    internal const int Seed = 10010;

    /// <summary>
    /// Максимальное число элементов длинной серии.
    /// </summary>
    internal const int MaxSeriesCount = 1_048_576;

    /// <summary>
    /// Число плотных находок для финального сценария ScanText.
    /// </summary>
    internal const int DenseFindingCount = 100_000;

    /// <summary>
    /// Длина синтетического текста сканирования в UTF-16 code units.
    /// </summary>
    internal const int ScanTextLength = 1_000_000;

    /// <summary>
    /// Число различных позиций в плотном синтетическом тексте.
    /// </summary>
    private const int DenseSlots = 100_000;

    /// <summary>
    /// Начало первой плотной находки после Unicode-префикса.
    /// </summary>
    private const int BaseFindingStart = 6;

    /// <summary>
    /// Шаг между началами плотных находок.
    /// </summary>
    private const int DenseStride = 10;

    /// <summary>
    /// Длина каждой синтетической находки в UTF-16 code units.
    /// </summary>
    internal const int FindingLength = 4;

    private static readonly string _scanText = CreateScanTextCore();
    private static readonly long[] _denseStarts = CreateDenseStartsCore();
    private static readonly long[] _denseLengths = CreateDenseLengthsCore();
    private static readonly EntityCategory[] _denseCategories = CreateDenseCategoriesCore();
    private static readonly Finding[] _denseFindings = CreateDenseFindingsCore();

    /// <summary>
    /// Возвращает синтетический текст с Unicode-префиксом и ASCII-продолжением до предела ScanText.
    /// </summary>
    internal static string ScanText => _scanText;

    /// <summary>
    /// Возвращает начала плотных находок для всех элементов максимальной серии.
    /// </summary>
    internal static long[] DenseStarts => _denseStarts;

    /// <summary>
    /// Возвращает длины плотных находок для всех элементов максимальной серии.
    /// </summary>
    internal static long[] DenseLengths => _denseLengths;

    /// <summary>
    /// Возвращает категории плотных находок для всех элементов максимальной серии.
    /// </summary>
    internal static EntityCategory[] DenseCategories => _denseCategories;

    /// <summary>
    /// Возвращает заранее созданные находки для всех элементов максимальной серии.
    /// </summary>
    internal static Finding[] DenseFindings => _denseFindings;

    /// <summary>
    /// Создаёт синтетический текст с Unicode-префиксом заданной длины.
    /// </summary>
    /// <returns>Строка длины <see cref="ScanTextLength"/> из вымышленных символов.</returns>
    private static string CreateScanTextCore()
    {
        // Префикс содержит эмодзи, комбинируемый знак и CRLF, но плотные диапазоны начинаются правее него.
        const string prefix = "😀e\u0301\r\n";
        return prefix + new string(
            'x',
            ScanTextLength - prefix.Length);
    }

    /// <summary>
    /// Создаёт начала плотных находок с шагом внутри допустимого текста.
    /// </summary>
    /// <returns>Массив начал длиной <see cref="MaxSeriesCount"/>.</returns>
    private static long[] CreateDenseStartsCore()
    {
        // При повторении позиций сверх числа слотов начала остаются валидными и не выходят за предел текста.
        long[] starts = new long[MaxSeriesCount];

        for (int i = 0; i < starts.Length; i++)
        {
            starts[i] = BaseFindingStart + (long)(i % DenseSlots) * DenseStride;
        }

        return starts;
    }

    /// <summary>
    /// Создаёт длины плотных находок.
    /// </summary>
    /// <returns>Массив положительных длин длиной <see cref="MaxSeriesCount"/>.</returns>
    private static long[] CreateDenseLengthsCore()
    {
        // Все синтетические находки имеют одинаковую длину, чтобы изменение результата определяли координаты.
        long[] lengths = new long[MaxSeriesCount];
        Array.Fill(
            lengths,
            (long)FindingLength);

        return lengths;
    }

    /// <summary>
    /// Создаёт циклическую последовательность поддерживаемых категорий.
    /// </summary>
    /// <returns>Массив категорий длиной <see cref="MaxSeriesCount"/>.</returns>
    private static EntityCategory[] CreateDenseCategoriesCore()
    {
        // Три поддерживаемые категории чередуются, чтобы проверка и сортировка не видели одно постоянное значение.
        var categories = new EntityCategory[MaxSeriesCount];

        for (int i = 0; i < categories.Length; i++)
        {
            categories[i] = (i % 3) switch
            {
                0 => EntityCategory.Phone,
                1 => EntityCategory.Email,
                _ => EntityCategory.Inn
            };
        }

        return categories;
    }

    /// <summary>
    /// Создаёт доменные находки для готового режима сканирования и последовательностей.
    /// </summary>
    /// <returns>Массив валидных находок длиной <see cref="MaxSeriesCount"/>.</returns>
    private static Finding[] CreateDenseFindingsCore()
    {
        // Массивы координат уже подготовлены, а фабрики вызываются только при инициализации вне измерения.
        var findings = new Finding[MaxSeriesCount];

        for (int i = 0; i < findings.Length; i++)
        {
            TextRange range = TextRange.Create(
                _denseStarts[i],
                _denseLengths[i]) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            findings[i] = Finding.Create(
                range,
                _denseCategories[i]) switch
            {
                Finding value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
            };
        }

        return findings;
    }

    /// <summary>
    /// Создаёт диапазон из заведомо корректных синтетических координат.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина.</param>
    /// <returns>Проверенный доменный диапазон.</returns>
    internal static TextRange CreateRange(
        long start,
        long length)
    {
        // Невозможный отказ на подготовленных координатах останавливает подготовку с безопасным кодом.
        return TextRange.Create(
            start,
            length) switch
        {
            TextRange value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт находку из заведомо корректных синтетических диапазона и категории.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Положительная длина.</param>
    /// <param name="category">Поддерживаемая категория.</param>
    /// <returns>Проверенная доменная находка.</returns>
    internal static Finding CreateFinding(
        long start,
        long length,
        EntityCategory category)
    {
        // Сначала проверяется диапазон, затем категория; оба отказа были бы ошибкой подготовки данных.
        TextRange range = CreateRange(
            start,
            length);

        return Finding.Create(
            range,
            category) switch
        {
            Finding value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт последовательные находки одной категории для сценариев с несколькими детекторами.
    /// </summary>
    /// <param name="count">Количество находок.</param>
    /// <param name="firstStart">Начало первой находки.</param>
    /// <param name="category">Категория находок.</param>
    /// <returns>Массив валидных находок с шагом десять единиц.</returns>
    internal static Finding[] CreateSequentialFindings(
        int count,
        long firstStart,
        EntityCategory category)
    {
        // Каждая находка отделена промежутком, чтобы координаты были различны и помещались в допустимый текст.
        var findings = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            findings[i] = CreateFinding(
                firstStart + i * DenseStride,
                FindingLength,
                category);
        }

        return findings;
    }

    /// <summary>
    /// Создаёт смешанный синтетический текст заданной длины в UTF-16 code units.
    /// </summary>
    /// <param name="length">Требуемая длина строки; не может быть отрицательной.</param>
    /// <returns>Строка с кириллицей, латиницей, эмодзи, CRLF и комбинируемым знаком.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> меньше нуля.</exception>
    internal static string CreateMixedText(int length)
    {
        // Отрицательная длина не может быть длиной строки.
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        // Короткий шаблон повторяется целиком, чтобы не обрывать суррогатную пару при заполнении.
        const string pattern = "Ж\r\n😀e\u0301z a";
        var builder = new StringBuilder(length);

        while (builder.Length + pattern.Length <= length)
        {
            builder.Append(pattern);
        }

        // Остаток заполняется ASCII-символом, который не создаёт новых суррогатных пар.
        builder.Append(
            'x',
            length - builder.Length);

        return builder.ToString();
    }

    /// <summary>
    /// Создаёт диапазоны с заданной долей отказов для распределённой или сгруппированной нагрузки.
    /// </summary>
    /// <param name="count">Общее количество диапазонов.</param>
    /// <param name="failurePercent">Доля отказов от 0 до 100.</param>
    /// <param name="grouped">Располагать ли отказы подряд в начале серии.</param>
    /// <returns>Массив валидных и невалидных для окна диапазонов.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> отрицателен, <paramref name="failurePercent"/> вне диапазона или превышает допустимый размер серии.
    /// </exception>
    internal static TextRange[] CreateFailureRanges(
        int count,
        int failurePercent,
        bool grouped)
    {
        // Некорректные параметры нагрузки не должны молча менять распределение отказов.
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            count,
            MaxSeriesCount);
        ArgumentOutOfRangeException.ThrowIfNegative(failurePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            failurePercent,
            100);

        // Число отказов округляется до ближайшего целого, чтобы один процент не исчезал на короткой серии.
        int failureCount = (int)(((long)count * failurePercent + 50) / 100);
        var ranges = new TextRange[count];

        for (int i = 0; i < count; i++)
        {
            // Сначала формируем общий набор, включая одинаковые координаты успешных диапазонов.
            if (i >= failureCount)
            {
                // Успешный диапазон лежит в ASCII-продолжении и не разрезает суррогатную пару.
                ranges[i] = CreateRange(
                    BaseFindingStart + (long)(i % DenseSlots) * DenseStride,
                    FindingLength);
                continue;
            }

            // Чередуются два разных ожидаемых отказа: default и разрез эмодзи в Unicode-префиксе.
            ranges[i] = i % 2 == 0
                ? default
                : CreateRange(
                    0L,
                    1L);
        }

        // Меняем только порядок уже готовых значений вне измеряемого вызова.
        if (!grouped)
        {
            new Random(Seed).Shuffle(ranges);
        }

        return ranges;
    }
}
