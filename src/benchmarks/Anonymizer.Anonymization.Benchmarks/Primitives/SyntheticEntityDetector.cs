using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Синтетический детектор для замера <c>ScanText</c>: возвращает готовый список либо создаёт находки заново.
/// </summary>
/// <remarks>
/// Детектор не выполняет поиск персональных данных и не претендует на измерение реального обнаружения.<br/>
/// В режиме готовых находок завершённая задача и список подготовлены вне измерения.<br/>
/// В режиме создания задачи в каждом вызове заново вызывает доменные фабрики для подготовленных числовых координат.
/// </remarks>
internal sealed class SyntheticEntityDetector : IEntityDetector
{
    private readonly Task<IReadOnlyList<Finding>>? _readyTask;
    private readonly long[]? _starts;
    private readonly long[]? _lengths;
    private readonly EntityCategory[]? _categories;
    private readonly int _count;
    private readonly long _coordinateOffset;

    /// <summary>
    /// Создаёт детектор в режиме заранее подготовленных находок.
    /// </summary>
    /// <param name="readyTask">Заранее созданная завершённая задача с этим списком.</param>
    private SyntheticEntityDetector(Task<IReadOnlyList<Finding>> readyTask)
    {
        // В готовом режиме все объекты уже существуют, а завершённая задача удерживает переданный список.
        _readyTask = readyTask;
    }

    /// <summary>
    /// Создаёт детектор в режиме создания находок из подготовленных координат.
    /// </summary>
    /// <param name="starts">Готовые начала диапазонов.</param>
    /// <param name="lengths">Готовые длины диапазонов.</param>
    /// <param name="categories">Готовые категории находок.</param>
    /// <param name="count">Число создаваемых находок.</param>
    /// <param name="coordinateOffset">Добавка к началам, позволяющая нескольким детекторам давать разные координаты.</param>
    private SyntheticEntityDetector(
        long[] starts,
        long[] lengths,
        EntityCategory[] categories,
        int count,
        long coordinateOffset)
    {
        // Числовые массивы подготовлены заранее и только читаются во время измеряемого вызова.
        _starts = starts;
        _lengths = lengths;
        _categories = categories;
        _count = count;
        _coordinateOffset = coordinateOffset;
    }

    /// <summary>
    /// Создаёт детектор, возвращающий заранее подготовленный список находок.
    /// </summary>
    /// <param name="findings">Готовый список находок.</param>
    /// <returns>Детектор готового режима.</returns>
    internal static SyntheticEntityDetector FromReadyFindings(IReadOnlyList<Finding> findings)
    {
        // Завершённая задача создаётся один раз в подготовке, чтобы не приписывать её стоимость обработчику.
        Task<IReadOnlyList<Finding>> readyTask = Task.FromResult(findings);

        return new SyntheticEntityDetector(readyTask);
    }

    /// <summary>
    /// Создаёт детектор, который в каждом вызове заново создаёт находки из числовых координат.
    /// </summary>
    /// <param name="starts">Подготовленные начала диапазонов.</param>
    /// <param name="lengths">Подготовленные длины диапазонов.</param>
    /// <param name="categories">Подготовленные категории.</param>
    /// <param name="count">Число создаваемых находок.</param>
    /// <param name="coordinateOffset">Добавка к глобальным началам для разнесения детекторов.</param>
    /// <returns>Детектор режима создания находок.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> отрицателен или превышает размер массивов.</exception>
    internal static SyntheticEntityDetector FromCoordinates(
        long[] starts,
        long[] lengths,
        EntityCategory[] categories,
        int count,
        long coordinateOffset = 0)
    {
        // Число создаваемых находок не может выйти за пределы любого подготовленного массива.
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            count,
            starts.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            count,
            lengths.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            count,
            categories.Length);

        // Массивы не копируются: это подготовленные входы, а не результат измерения.
        return new SyntheticEntityDetector(
            starts,
            lengths,
            categories,
            count,
            coordinateOffset);
    }

    /// <summary>
    /// Возвращает готовый список либо создаёт находки из координат и завершает задачу результатом.
    /// </summary>
    /// <param name="text">Окно текста, переданное обработчиком.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с готовым или созданным списком находок.</returns>
    /// <exception cref="InvalidOperationException">Невозможный отказ доменной фабрики на подготовленных координатах.</exception>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        // Детектор обязан уважать уже запрошенную отмену до возврата даже готового списка.
        cancellationToken.ThrowIfCancellationRequested();

        // В готовом режиме возвращается та же задача и тот же список, созданные вне измерения.
        if (_readyTask is not null)
        {
            return _readyTask;
        }

        // Готовые массивы гарантированно присутствуют во втором режиме.
        if (_count == 0)
        {
            // Пустой результат не требует нового массива или задачи.
            return Task.FromResult<IReadOnlyList<Finding>>(Array.Empty<Finding>());
        }

        // Массив результата создаётся в каждом вызове, как и сами доменные значения.
        var created = new Finding[_count];
        Fill(
            created,
            false,
            cancellationToken);
        // Создание завершённой задачи входит в стоимость режима создания находок.
        IReadOnlyList<Finding> result = created;

        return Task.FromResult(result);
    }

    /// <summary>Создаёт всю выдачу с общими правилами и выбранным способом передачи результата.</summary>
    internal void Fill(
        Span<Finding> created,
        bool publicFactories,
        CancellationToken cancellationToken)
    {
        // Контрольный вариант сохраняет исходные публичные вызовы для парного сравнения.
        long[] starts = _starts!;
        long[] lengths = _lengths!;
        EntityCategory[] categories = _categories!;
        ArgumentOutOfRangeException.ThrowIfNotEqual(
            created.Length,
            _count);

        if (publicFactories)
        {
            FillPublic(
                created,
                starts,
                lengths,
                categories,
                cancellationToken);

            return;
        }

        // В цикле передаём обе структуры напрямую. Ошибки сохраняют исходный код отказа.
        for (int i = 0; i < created.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!TextRange.TryCreate(
                starts[i] + _coordinateOffset,
                lengths[i],
                out TextRange range,
                out OperationError? error)
                || !Finding.TryCreate(
                    range,
                    categories[i],
                    out created[i],
                    out error))
            {
                throw new InvalidOperationException($"Некорректная синтетическая находка: {error.Code}.");
            }
        }
    }

    /// <summary>Воспроизводит исходный путь через публичные фабрики на том же массиве координат.</summary>
    private void FillPublic(
        Span<Finding> created,
        long[] starts,
        long[] lengths,
        EntityCategory[] categories,
        CancellationToken cancellationToken)
    {
        // Оба успешных результата содержат структуры, поэтому измеряется и стоимость их упаковки.
        for (int i = 0; i < created.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Фабрики диапазона и находки вызываются заново; невозможный отказ содержит только безопасный код.
            TextRange range = TextRange.Create(
                starts[i] + _coordinateOffset,
                lengths[i]) switch
            {
                TextRange value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
            };
            created[i] = Finding.Create(
                range,
                categories[i]) switch
            {
                Finding value => value,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
            };
        }
    }
}
