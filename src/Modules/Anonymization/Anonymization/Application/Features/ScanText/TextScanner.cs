using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Выполняет локальное сканирование текста для внешнего запроса и фонового задания.
/// </summary>
public sealed class TextScanner
{
    /// <summary>
    /// Позволяет пропускать детектор, если он заведомо не ищет ни одной нужной категории.
    /// </summary>
    internal interface ICategorized
    {
        /// <summary>
        /// Возвращает признак поддержки категории конкретным детектором.
        /// </summary>
        bool Supports(EntityCategory category);
    }

    /// <summary>
    /// Материализованный при создании сканера непустой набор детекторов.
    /// </summary>
    private readonly IEntityDetector[] _detectors;
    /// <summary>
    /// Сканировщик с ограниченным контекстом, доступный при поддержке оконного контракта всеми детекторами.
    /// </summary>
    private readonly WindowScanner? _scanner;

    /// <summary>
    /// Создаёт сканер с заданным набором детекторов.
    /// </summary>
    /// <param name="detectors">Непустой набор детекторов без <see langword="null"/>-элементов.</param>
    /// <exception cref="ArgumentNullException"><paramref name="detectors"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Набор пуст или содержит <see langword="null"/> вместо детектора.
    /// </exception>
    public TextScanner(IEnumerable<IEntityDetector> detectors)
    {
        // null-коллекция — ошибка вызова, а не пустой набор.
        ArgumentNullException.ThrowIfNull(detectors);

        // Материализуем набор один раз, чтобы перечисление DI-коллекции не зависело от числа вызовов сценария.
        _detectors = detectors.ToArray();

        // Пустой набор означал бы успешное сканирование без проверок, поэтому это ошибка конфигурации.
        if (_detectors.Length == 0)
        {
            throw new ArgumentException(
                "Нужен хотя бы один детектор сущностей.",
                nameof(detectors));
        }

        // null-элемент привёл бы к сбою во время сканирования; отклоняем его при создании сканера.
        if (_detectors.Any(detector => detector is null))
        {
            throw new ArgumentException(
                "Набор детекторов не должен содержать null.",
                nameof(detectors));
        }

        // При неограниченном контексте хотя бы одного детектора сохраняем исходный сценарий целиком.
        if (_detectors.All(detector => detector is IWindowDetector))
        {
            _scanner = new WindowScanner(_detectors.OfType<IWindowDetector>().ToArray());
        }
    }

    /// <summary>
    /// Сканирует проверенный текст и исключает находки за пределами выбранной области.
    /// </summary>
    /// <param name="text">Исходная строка или сегмент документа.</param>
    /// <param name="options">Выбор категорий либо полный поиск.</param>
    /// <param name="cancellationToken">Токен отмены обработки.</param>
    /// <returns>Проверенные координаты находок в исходной строке.</returns>
    public async Task<ScannedTextDto> ScanAsync(
        string text,
        WorkflowAnalysisOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        cancellationToken.ThrowIfCancellationRequested();

        // Многопрофильный детектор может вернуть и другие категории. Отбираем их до ревью.
        ScannedTextDto scanned = await DetectAsync(text, options, cancellationToken).ConfigureAwait(false);

        if (options?.AnalyzeCategories is null || scanned.Findings.Count == 0)
        {
            return scanned;
        }

        return new ScannedTextDto(scanned.Findings.Where(item => options.Analyzes(item.Category)).ToArray());
    }

    /// <summary>
    /// Выполняет оконный поиск либо последовательный вызов подходящих детекторов.
    /// </summary>
    private async Task<ScannedTextDto> DetectAsync(
        string text,
        WorkflowAnalysisOptions? options,
        CancellationToken cancellationToken)
    {
        // Делим только длинную строку. Малые запросы сохраняют полный путь обработки.
        if (_scanner is not null && text.Length > WindowScanner.Step)
        {
            return _scanner.Scan(
                text,
                cancellationToken);
        }

        // Создаём окно над исходной строкой и явно разбираем оба варианта общего результата.
        SourceText sourceText = SourceText.Create(text) switch
        {
            // Валидатор и домен согласованы, поэтому успешный вариант становится рабочим окном сценария.
            SourceText createdText => createdText,
            // Отказ домена после успешной валидации означает нарушение внутреннего контракта; код причины безопасен.
            OperationError sourceError => throw new InvalidOperationException(
                $"Домен отклонил текст после успешной валидации: {sourceError.Code}.")
        };

        // Один накопитель отслеживает порядок и удаляет повторы на границах детекторов.
        var normalizer = new FindingNormalizer();

        foreach (IEntityDetector detector in _detectors)
        {
            // Не запускаем следующую проверку после отмены при обходе предыдущего списка.
            cancellationToken.ThrowIfCancellationRequested();

            // Детекторы без сведений о категориях всегда участвуют в проверке.
            if (options?.AnalyzeCategories is { } categories && detector is ICategorized specialized &&
                !categories.Any(specialized.Supports))
            {
                continue;
            }

            IReadOnlyList<Finding>? findings = await detector
                .DetectAsync(
                    sourceText,
                    cancellationToken)
                .ConfigureAwait(false);

            // Отмена, запрошенная во время работы детектора, важнее обработки его результата.
            cancellationToken.ThrowIfCancellationRequested();

            // null вместо списка — нарушение контракта порта; не считаем его пустым результатом.
            if (findings is null)
            {
                throw new InvalidOperationException("Детектор вернул отсутствующий список находок.");
            }

            // Все координаты запроса локальны для исходной строки.
            normalizer.Append(
                text,
                findings,
                cancellationToken);
        }

        return normalizer.Finish(cancellationToken);
    }
}
