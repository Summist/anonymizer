using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Anonymizer.Anonymization.Domain.Categories;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Serialization;

/// <summary>
/// Сравнивает сериализацию массива находок в JSON штатным System.Text.Json и переиспользуемым <see cref="Utf8JsonWriter"/>.
/// </summary>
/// <remarks>
/// Это не замер API-эндпоинта: сеть, Kestrel и сжатие здесь не участвуют. Цель — выбрать способ записи JSON,<br/>
/// который не создаёт промежуточных строк и по возможности не аллоцирует буфер на каждый запрос.<br/>
/// Reflection-вариант включён только для сравнения; в продуктовом коде нужен source-generated контекст.<br/>
/// Все варианты пишут одинаковые поля DTO; имена свойств в reflection-варианте заданы через Web-настройки,<br/>
/// чтобы формат был близок к source-generated и ручному writer.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class FindingSerializationBenchmarks : IDisposable
{
    private static readonly JsonSerializerOptions _reflectionOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonEncodedText _startProperty = JsonEncodedText.Encode("start");
    private static readonly JsonEncodedText _lengthProperty = JsonEncodedText.Encode("length");
    private static readonly JsonEncodedText _categoryProperty = JsonEncodedText.Encode("category");

    private FindingJsonDto[] _items = [];
    private ArrayBufferWriter<byte> _buffer = null!;
    private Utf8JsonWriter _writer = null!;

    /// <summary>
    /// Возвращает или задаёт количество находок, сериализуемых за одну операцию бенчмарка.
    /// </summary>
    [Params(100, 1_000, 10_000)]
    public int Count { get; set; }

    /// <summary>
    /// Готовит DTO и переиспользуемые буфер с JSON-writer для выбранного количества находок.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // DTO создаются до измерения; сам замер отвечает только за преобразование в JSON.
        _items = new FindingJsonDto[Count];

        for (int i = 0; i < Count; i++)
        {
            _items[i] = new FindingJsonDto(
                i * 8L,
                16L,
                EntityCategory.Phone);
        }

        // Буфер создаётся с запасом, чтобы во время измерения не происходило роста и лишних аллокаций.
        _buffer = new ArrayBufferWriter<byte>(Math.Max(
            1_024,
            Count * 64));
        _writer = new Utf8JsonWriter(_buffer);
    }

    /// <summary>
    /// Сериализует DTO массив в UTF-8 через source-generated контекст System.Text.Json.
    /// </summary>
    /// <returns>Длина полученного JSON в байтах.</returns>
    [Benchmark(Baseline = true)]
    public int Serialize_SourceGenerated()
    {
        // Source-generated контекст не требует reflection-метаданных; на каждый вызов возвращается новый byte[].
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(
            _items,
            BenchmarkJsonContext.Default.FindingJsonDtoArray);

        return utf8.Length;
    }

    /// <summary>
    /// Сериализует DTO массив через reflection-метаданные System.Text.Json для сравнения с source generation.
    /// </summary>
    /// <returns>Длина полученного JSON в байтах.</returns>
    [Benchmark]
    public int Serialize_Reflection()
    {
        // Reflection-путь сохранён только как контрольная точка; в AOT/trimmed-публикации он не подходит.
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(
            _items,
            _reflectionOptions);

        return utf8.Length;
    }

    /// <summary>
    /// Записывает JSON вручную через переиспользуемый <see cref="Utf8JsonWriter"/> и <see cref="ArrayBufferWriter{T}"/>.
    /// </summary>
    /// <returns>Длина записанного JSON в байтах.</returns>
    [Benchmark]
    public int Write_ReusedUtf8JsonWriter()
    {
        // Очищаем уже выделенный буфер и переиспользуем writer; в установившемся режиме новых массивов не создаётся.
        _buffer.Clear();
        _writer.Reset(_buffer);
        _writer.WriteStartArray();

        foreach (FindingJsonDto item in _items)
        {
            // Имена свойств заранее закодированы в UTF-8 и переиспользуются; строковых ключей на каждый объект нет.
            _writer.WriteStartObject();
            _writer.WriteNumber(
                _startProperty,
                item.Start);
            _writer.WriteNumber(
                _lengthProperty,
                item.Length);
            _writer.WriteNumber(
                _categoryProperty,
                (int)item.Category);
            _writer.WriteEndObject();
        }

        _writer.WriteEndArray();
        _writer.Flush();

        return _buffer.WrittenCount;
    }

    /// <summary>
    /// Освобождает JSON-writer после завершения сценария бенчмарка.
    /// </summary>
    public void Dispose()
    {
        // Writer создан один раз в GlobalSetup и переиспользовался между итерациями; освобождаем его в конце жизни экземпляра.
        _writer.Dispose();
        GC.SuppressFinalize(this);
    }
}
