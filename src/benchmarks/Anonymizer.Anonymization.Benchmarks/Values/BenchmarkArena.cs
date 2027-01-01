using System.Buffers;
using System.Collections.Concurrent;

namespace Anonymizer.Anonymization.Benchmarks.Values;

/// <summary>
/// Экспериментальная арена для значений одного типа: один буфер на операцию и выдача непрерывных участков.
/// </summary>
/// <typeparam name="T">Тип элементов; поддерживаются только значимые типы, чтобы не удерживать ссылки после возврата в пул.</typeparam>
/// <remarks>
/// Идея взята из подхода Arena в <c>CSharp-test</c>, но реализация написана независимо и только для бенчмарка.<br/>
/// Экземпляр арены не потокобезопасен: его нельзя использовать из нескольких потоков одновременно.<br/>
/// Буфер арендуется один раз на операцию и переиспользуется через пул; при нехватке ёмкости создаётся новый буфер,<br/>
/// а старый не возвращается в <see cref="ArrayPool{T}"/>, поэтому арена рассчитана на один заранее оценённый объём.<br/>
/// В продуктовом коде такой тип не используется.
/// </remarks>
internal sealed class BenchmarkArena<T>
    where T : struct
{
    private static readonly ConcurrentBag<BenchmarkArena<T>> _pool = [];
    private T[] _buffer = [];
    private int _count;
    private bool _inUse;

    /// <summary>
    /// Берёт свободную арену из пула и гарантирует, что в ней можно выделить не меньше <paramref name="capacity"/> элементов.
    /// </summary>
    /// <param name="capacity">Требуемое количество элементов.</param>
    /// <returns>Свободная арена с достаточной ёмкостью.</returns>
    public static BenchmarkArena<T> Rent(int capacity)
    {
        // Арена не потокобезопасна: освобождённый экземпляр повторно используется только одним потоком за раз.
        if (!_pool.TryTake(out BenchmarkArena<T>? arena))
        {
            arena = new BenchmarkArena<T>();
        }

        // Сбрасываем счётчик и заново проверяем ёмкость под текущий размер задачи.
        arena._count = 0;
        arena._inUse = true;
        arena.EnsureCapacity(capacity);

        return arena;
    }

    /// <summary>
    /// Выделяет непрерывный участок из буфера арены.
    /// </summary>
    /// <param name="length">Количество элементов; должно помещаться в уже зарезервированную ёмкость.</param>
    /// <returns>Участок, который заполняет вызывающий код.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> меньше нуля.</exception>
    /// <exception cref="InvalidOperationException">В арене недостаточно зарезервированной ёмкости.</exception>
    public Span<T> Allocate(int length)
    {
        // Оба вида представления используют один счётчик выдачи.
        return AllocateSegment(length).AsSpan();
    }

    /// <summary>Предоставляет точные границы для потребителей, принимающих список.</summary>
    internal ArraySegment<T> AllocateSegment(int length)
    {
        // Отрицательная длина не имеет смысла; ноль допустим и даёт пустой участок.
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if (!_inUse)
        {
            throw new InvalidOperationException("Арена уже возвращена в пул.");
        }

        // Ёмкость резервируется в Rent; рост во время использования сделал бы ранее выданные участки несогласованными.
        if (_count + length > _buffer.Length)
        {
            throw new InvalidOperationException("Арена не имеет достаточной ёмкости; зарезервируйте её в Rent.");
        }

        // Bump-allocator: просто сдвигаем счётчик и отдаём срез уже выделенного буфера.
        int start = _count;
        _count += length;

        return new ArraySegment<T>(
            _buffer,
            start,
            length);
    }

    /// <summary>
    /// Возвращает арену в пул для повторного использования.
    /// </summary>
    public void Dispose()
    {
        // Повторный Dispose не должен дважды класть один экземпляр в пул.
        if (!_inUse)
        {
            return;
        }

        // Сбрасываем только счётчик: буфер остаётся в арене и переиспользуется при следующем Rent.
        _count = 0;
        _inUse = false;
        _pool.Add(this);
    }

    /// <summary>
    /// Выделяет буфер нужного размера, если текущий слишком мал.
    /// </summary>
    /// <param name="capacity">Требуемое количество элементов.</param>
    private void EnsureCapacity(int capacity)
    {
        // Буфер не уменьшается: высоководная отметка остаётся в пуле, как и у исходной арены.
        if (_buffer.Length >= capacity)
        {
            return;
        }

        // Значимые типы не содержат ссылок, поэтому неинициализированный массив безопасен: вызывающий код заполняет все читаемые элементы.
        _buffer = GC.AllocateUninitializedArray<T>(capacity);
    }
}
