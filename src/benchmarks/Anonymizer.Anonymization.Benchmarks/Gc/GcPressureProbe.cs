using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Anonymizer.Anonymization.Benchmarks.Values;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Gc;

/// <summary>
/// Замеряет поколения GC, удержанную память и аллокации для разных объёмов диапазонов, находок и текста.
/// </summary>
/// <remarks>
/// Показывает поколение массива после заполнения и оценивает объём живой памяти до и после снятия ссылки.<br/>
/// Во время заполнения возможны сборки мусора, поэтому по одному поколению нельзя определить место выделения.<br/>
/// Для точных замеров времени используются бенчмарки из каталогов <c>Values</c> и <c>Text</c>.<br/>
/// Проба запускается командой <c>dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- gc</c>.
/// </remarks>
internal static class GcPressureProbe
{
    private static readonly int[] _storageCounts = [1_000, 4_096, 16_384, 65_536, 262_144, 1_048_576];
    private static readonly int[] _textLengths = [16_384, 65_536, 1_048_576, 16_777_216];

    /// <summary>
    /// Запускает GC-пробу и печатает окружение, таблицу массивов и таблицу крупных текстов.
    /// </summary>
    public static void Run()
    {
        // Сначала фиксируем окружение: режим GC и рантайм сильно влияют на поколения и удержание памяти.
        Console.WriteLine("GC-проба Anonymizer.Anonymization.Benchmarks");
        WriteInvariant($"Runtime: {RuntimeInformation.FrameworkDescription}");
        WriteInvariant($"Server GC: {GCSettings.IsServerGC}; LatencyMode: {GCSettings.LatencyMode}");
        WriteInvariant($"Доступно памяти процессу, Б: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes:N0}");
        Console.WriteLine();

        // Прогреваем JIT и пути выделения на маленьких размерах, чтобы первый измеряемый замер не включал компиляцию.
        _ = MeasureArray(
            1_000,
            CreateRangeClasses);
        _ = MeasureArray(
            1_000,
            CreateRangeStructs);
        _ = MeasureArray(
            1_000,
            CreateFindingClasses);
        _ = MeasureArray(
            1_000,
            CreateFindingHybrids);
        _ = MeasureArray(
            1_000,
            CreateFindingStructs);

        RunStorageProbe();
        Console.WriteLine();

        // Прогреваем текстовую часть на минимальной длине, чтобы одноразовые аллокации не попали в первый замер.
        _ = MeasureText(_textLengths[0]);
        RunTextProbe();
    }

    /// <summary>
    /// Печатает таблицу создания массивов диапазонов и находок при разном количестве элементов.
    /// </summary>
    private static void RunStorageProbe()
    {
        // Заголовок объясняет, что «Живёт» — это прирост живой памяти при удержании массива, а «После GC» — остаток после освобождения.
        Console.WriteLine("Массивы диапазонов и находок (на одну операцию создания массива):");
        WriteInvariant($"{"Вариант",-24} {"Кол-во",10} {"Выделено, Б",14} {"Живёт, Б",14} {"После GC, Б",13} {"Gen",4} {"Время, мс",10}");

        // Сопоставляем поколения и затраты памяти для разных представлений при одном размере массива.
        foreach (int count in _storageCounts)
        {
            PrintStorageRow(
                "TextRange: классы",
                count,
                MeasureArray(
                    count,
                    CreateRangeClasses));
            PrintStorageRow(
                "TextRange: структуры",
                count,
                MeasureArray(
                    count,
                    CreateRangeStructs));
            PrintStorageRow(
                "Finding: классы",
                count,
                MeasureArray(
                    count,
                    CreateFindingClasses));
            PrintStorageRow(
                "Finding: гибрид",
                count,
                MeasureArray(
                    count,
                    CreateFindingHybrids));
            PrintStorageRow(
                "Finding: структуры",
                count,
                MeasureArray(
                    count,
                    CreateFindingStructs));
        }
    }

    /// <summary>
    /// Печатает таблицу аллокаций и удержания для крупных строк и обёртки <see cref="SourceText"/>.
    /// </summary>
    private static void RunTextProbe()
    {
        // Показываем, что большая строка становится объектом LOH, а SourceText добавляет лишь маленькую обёртку без копии текста.
        Console.WriteLine("Крупный текст и SourceText (на одну операцию создания):");
        WriteInvariant($"{"Символов",10} {"Строка, Б",14} {"Gen строки",10} {"SourceText, Б",14} {"Живёт строка, Б",17} {"SourceText добавляет, Б",24} {"После GC, Б",13} {"Время, мс",10}");

        foreach (int length in _textLengths)
        {
            (
                long stringAllocatedBytes,
                int stringGeneration,
                long sourceTextAllocatedBytes,
                long retainedWithStringBytes,
                long retainedWithSourceTextBytes,
                long leftAfterReleaseBytes,
                double elapsedMilliseconds) = MeasureText(length);

            // Строка отчёта содержит только размеры и идентификаторы, без содержимого синтетического текста.
            WriteInvariant($"{length,10:N0} {stringAllocatedBytes,14:N0} {stringGeneration,10} {sourceTextAllocatedBytes,14:N0} {retainedWithStringBytes,17:N0} {retainedWithSourceTextBytes,24:N0} {leftAfterReleaseBytes,13:N0} {elapsedMilliseconds,10:F3}");
        }
    }

    /// <summary>
    /// Создаёт массив диапазонов-классов для GC-пробы.
    /// </summary>
    /// <param name="count">Количество диапазонов.</param>
    /// <returns>Заполненный массив диапазонов-классов.</returns>
    private static TextRangeClass[] CreateRangeClasses(int count)
    {
        // Заполняем массив объектами, чтобы каждый диапазон был отдельной аллокацией в куче.
        var ranges = new TextRangeClass[count];

        for (int i = 0; i < count; i++)
        {
            ranges[i] = TextRangeClass.Create(
                i * 8L,
                16L);
        }

        return ranges;
    }

    /// <summary>
    /// Создаёт массив доменных диапазонов-структур для GC-пробы.
    /// </summary>
    /// <param name="count">Количество диапазонов.</param>
    /// <returns>Заполненный массив доменных диапазонов.</returns>
    private static TextRange[] CreateRangeStructs(int count)
    {
        // Заполняем массив значениями: при больших размерах весь массив уходит в LOH одним объектом.
        var ranges = new TextRange[count];

        for (int i = 0; i < count; i++)
        {
            TextRange range = TextRange.Create(
                i * 8L,
                16L) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            ranges[i] = range;
        }

        return ranges;
    }

    /// <summary>
    /// Создаёт массив классовых находок с классовыми диапазонами для GC-пробы.
    /// </summary>
    /// <param name="count">Количество находок.</param>
    /// <returns>Заполненный массив классовых находок.</returns>
    private static FindingClass[] CreateFindingClasses(int count)
    {
        // На каждую находку создаются два маленьких объекта, которые живут в SOH и требуют работы сборщика мусора.
        var findings = new FindingClass[count];

        for (int i = 0; i < count; i++)
        {
            var range = TextRangeClass.Create(
                i * 8L,
                16L);
            findings[i] = FindingClass.Create(
                range,
                EntityCategory.Phone);
        }

        return findings;
    }

    /// <summary>
    /// Создаёт массив гибридных находок-классов со структурным диапазоном для GC-пробы.
    /// </summary>
    /// <param name="count">Количество находок.</param>
    /// <returns>Заполненный массив гибридных находок.</returns>
    private static FindingClassWithStructRange[] CreateFindingHybrids(int count)
    {
        // Диапазон лежит внутри класса значением, поэтому на находку остаётся один объект в куче.
        var findings = new FindingClassWithStructRange[count];

        for (int i = 0; i < count; i++)
        {
            TextRange range = TextRange.Create(
                i * 8L,
                16L) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            findings[i] = FindingClassWithStructRange.Create(
                range,
                EntityCategory.Phone);
        }

        return findings;
    }

    /// <summary>
    /// Создаёт массив доменных находок-структур для GC-пробы.
    /// </summary>
    /// <param name="count">Количество находок.</param>
    /// <returns>Заполненный массив доменных находок.</returns>
    private static Finding[] CreateFindingStructs(int count)
    {
        // Массив хранит значения Finding подряд; при больших размерах он становится одним объектом LOH.
        var findings = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            TextRange range = TextRange.Create(
                i * 8L,
                16L) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            Finding finding = Finding.Create(
                range,
                EntityCategory.Phone) switch
            {
                Finding value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
            };
            findings[i] = finding;
        }

        return findings;
    }

    /// <summary>
    /// Создаёт массив заданным способом и измеряет аллокации, удержание, поколение массива и время.
    /// </summary>
    /// <typeparam name="T">Тип элемента создаваемого массива.</typeparam>
    /// <param name="count">Количество элементов массива.</param>
    /// <param name="factory">Фабрика, создающая и заполняющая массив.</param>
    /// <returns>Размеры аллокаций и удержания, поколение массива и время создания в миллисекундах.</returns>
    private static (long AllocatedBytes, long RetainedBytes, long LeftAfterReleaseBytes, int StorageGeneration, double ElapsedMilliseconds) MeasureArray<T>(
        int count,
        Func<int, T[]> factory)
    {
        // Небольшой прогревающий вызов выполняем до базовой линии, чтобы JIT и статические инициализации не искажали замер.
        T[] warmup = factory(Math.Min(
            count,
            1_000));
        GC.KeepAlive(warmup);

        // Полная сборка и фиксация базовой линии дают стабильную точку отсчёта для живой памяти.
        ForceFullGc();
        long liveBefore = GC.GetTotalMemory(forceFullCollection: true);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        // Создание и удержание измеряем в отдельном невстраиваемом методе, чтобы после его возврата ссылка на массив исчезла.
        (long allocatedBytes, long retainedBytes, int storageGeneration, double elapsedMilliseconds) =
            CreateAndMeasureLive(
                count,
                factory,
                liveBefore,
                allocatedBefore);

        // После возврата из помощника массив уже недостижим; проверяем, что полная сборка его действительно освобождает.
        ForceFullGc();
        long liveAfterRelease = GC.GetTotalMemory(forceFullCollection: true);

        return (
            allocatedBytes,
            retainedBytes,
            liveAfterRelease - liveBefore,
            storageGeneration,
            elapsedMilliseconds);
    }

    /// <summary>
    /// Создаёт массив, измеряет его аллокации, поколение и живую память, пока массив удерживается в этом методе.
    /// </summary>
    /// <typeparam name="T">Тип элемента создаваемого массива.</typeparam>
    /// <param name="count">Количество элементов массива.</param>
    /// <param name="factory">Фабрика, создающая и заполняющая массив.</param>
    /// <param name="liveBefore">Живая память до создания массива, Б.</param>
    /// <param name="allocatedBefore">Счётчик аллокаций текущего потока до создания массива, Б.</param>
    /// <returns>Аллокации, удержанную память, поколение массива и время создания в миллисекундах.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long AllocatedBytes, long RetainedBytes, int StorageGeneration, double ElapsedMilliseconds) CreateAndMeasureLive<T>(
        int count,
        Func<int, T[]> factory,
        long liveBefore,
        long allocatedBefore)
    {
        // Читаем метки времени без создания объекта секундомера внутри замера памяти.
        long startedAt = Stopwatch.GetTimestamp();
        T[] storage = factory(count);
        double elapsedMilliseconds = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

        long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
        int storageGeneration = GC.GetGeneration(storage);

        // Удерживаем массив во время полной сборки, чтобы измерить, сколько живой памяти он занимает на самом деле.
        long liveWithStorage = GC.GetTotalMemory(forceFullCollection: true);
        GC.KeepAlive(storage);

        return (
            allocatedAfter - allocatedBefore,
            liveWithStorage - liveBefore,
            storageGeneration,
            elapsedMilliseconds);
    }

    /// <summary>
    /// Создаёт большую строку и обёртку <see cref="SourceText"/>, измеряя аллокации, поколения и удержание памяти.
    /// </summary>
    /// <param name="length">Длина строки в UTF-16 code units.</param>
    /// <returns>Размеры аллокаций и удержания, поколение строки и время создания в миллисекундах.</returns>
    private static (
        long StringAllocatedBytes,
        int StringGeneration,
        long SourceTextAllocatedBytes,
        long RetainedWithStringBytes,
        long RetainedWithSourceTextBytes,
        long LeftAfterReleaseBytes,
        double ElapsedMilliseconds) MeasureText(int length)
    {
        // Подготовка к измерению: полная сборка и базовая линия живой памяти.
        ForceFullGc();
        long liveBefore = GC.GetTotalMemory(forceFullCollection: true);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        // Создание и удержание выполняем в отдельном невстраиваемом методе, чтобы после возврата строку можно было освободить.
        (
            long stringAllocatedBytes,
            int stringGeneration,
            long sourceTextAllocatedBytes,
            long retainedWithStringBytes,
            long retainedWithSourceTextBytes,
            double elapsedMilliseconds) = CreateTextAndMeasureLive(
                length,
                liveBefore,
                allocatedBefore);

        // После возврата из помощника ссылки на строку и SourceText исчезли; проверяем освобождение памяти полной сборкой.
        ForceFullGc();
        long liveAfterRelease = GC.GetTotalMemory(forceFullCollection: true);

        return (
            stringAllocatedBytes,
            stringGeneration,
            sourceTextAllocatedBytes,
            retainedWithStringBytes,
            retainedWithSourceTextBytes,
            liveAfterRelease - liveBefore,
            elapsedMilliseconds);
    }

    /// <summary>
    /// Создаёт большую строку и обёртку <see cref="SourceText"/>, удерживая их до конца метода для замера живой памяти.
    /// </summary>
    /// <param name="length">Длина строки в UTF-16 code units.</param>
    /// <param name="liveBefore">Живая память до создания строки, Б.</param>
    /// <param name="allocatedBefore">Счётчик аллокаций текущего потока до создания строки, Б.</param>
    /// <returns>Аллокации строки и обёртки, поколение строки, удержанную память и время создания в миллисекундах.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (
        long StringAllocatedBytes,
        int StringGeneration,
        long SourceTextAllocatedBytes,
        long RetainedWithStringBytes,
        long RetainedWithSourceTextBytes,
        double ElapsedMilliseconds) CreateTextAndMeasureLive(
            int length,
            long liveBefore,
            long allocatedBefore)
    {
        // Счётчик выделенной памяти должен учитывать строку без объекта секундомера.
        long startedAt = Stopwatch.GetTimestamp();
        string text = new(
            'а',
            length);
        double elapsedMilliseconds = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

        long stringAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        int stringGeneration = GC.GetGeneration(text);
        long liveWithString = GC.GetTotalMemory(forceFullCollection: true);

        // Создаём SourceText поверх уже готовой строки: ожидаем маленькую обёртку без копирования текста.
        long allocatedBeforeSource = GC.GetAllocatedBytesForCurrentThread();
        SourceText source = SourceText.Create(text) switch
        {
            SourceText value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
        long sourceTextAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeSource;
        long liveWithSource = GC.GetTotalMemory(forceFullCollection: true);
        GC.KeepAlive(source);

        return (
            stringAllocatedBytes,
            stringGeneration,
            sourceTextAllocatedBytes,
            liveWithString - liveBefore,
            liveWithSource - liveWithString,
            elapsedMilliseconds);
    }

    /// <summary>
    /// Печатает одну строку таблицы массивов.
    /// </summary>
    /// <param name="variant">Название варианта.</param>
    /// <param name="count">Количество элементов.</param>
    /// <param name="result">Результат замера массива.</param>
    private static void PrintStorageRow(
        string variant,
        int count,
        (long AllocatedBytes, long RetainedBytes, long LeftAfterReleaseBytes, int StorageGeneration, double ElapsedMilliseconds) result)
    {
        // Форматируем числа через инвариантную культуру, чтобы отчёт не зависел от региональных настроек машины.
        WriteInvariant($"{variant,-24} {count,10:N0} {result.AllocatedBytes,14:N0} {result.RetainedBytes,14:N0} {result.LeftAfterReleaseBytes,13:N0} {result.StorageGeneration,4} {result.ElapsedMilliseconds,10:F3}");
    }

    /// <summary>
    /// Принудительно запускает полную сборку мусора с ожиданием финализаторов.
    /// </summary>
    private static void ForceFullGc()
    {
        // Две сборки нужны, чтобы финализируемые объекты и оставшиеся после них ссылки тоже были учтены.
        GC.Collect(
            GC.MaxGeneration,
            GCCollectionMode.Forced,
            blocking: true,
            compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(
            GC.MaxGeneration,
            GCCollectionMode.Forced,
            blocking: true,
            compacting: true);
    }

    /// <summary>
    /// Пишет строку в консоль с инвариантной культурой форматирования.
    /// </summary>
    /// <param name="line">Форматируемая строка отчёта.</param>
    private static void WriteInvariant(FormattableString line)
    {
        // Инвариантная культура сохраняет одинаковый вид чисел и разделителей на любой машине.
        Console.WriteLine(FormattableString.Invariant(line));
    }
}
