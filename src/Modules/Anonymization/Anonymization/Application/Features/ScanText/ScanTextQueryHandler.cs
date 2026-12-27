using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Common;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.CQRS;

using FluentValidation;
using FluentValidation.Results;

using OperationError = Anonymizer.BuildingBlocks.Results.OperationError;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Обрабатывает запрос сканирования текста: валидирует вход, вызывает детекторы и нормализует находки.
/// </summary>
/// <remarks>
/// Сценарий работает с одним полным текстом в памяти и не читает файлы, не обращается к БД и не сохраняет состояние.<br/>
/// Входные данные проверяет <see cref="ScanTextQueryValidator"/> через FluentValidation; ошибки возвращаются как <see cref="ValidationFailed"/>.<br/>
/// Детекторы вызываются последовательно; сбой любого из них прерывает сценарий без частичного результата.<br/>
/// Находки проверяются относительно переданного текста, дубликаты удаляются, пересечения сохраняются для ревью.<br/>
/// Нарушение контракта детектора или домена после успешной валидации — техническая ошибка, а не бизнес-отказ.<br/>
/// При ограниченном контексте всех детекторов длинная строка обрабатывается с перекрытием по границам частей.
/// </remarks>
public sealed class ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScanTextResult>
{
    private readonly IValidator<ScanTextQuery> _validator;
    private readonly IEntityDetector[] _detectors;
    private readonly WindowScanner? _scanner;

    /// <summary>
    /// Создаёт обработчик сканирования с заданным набором детекторов.
    /// </summary>
    /// <param name="validator">Валидатор входных данных запроса.</param>
    /// <param name="detectors">Непустой набор детекторов без <see langword="null"/>-элементов.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="validator"/> или <paramref name="detectors"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Набор пуст или содержит <see langword="null"/> вместо детектора.
    /// </exception>
    public ScanTextQueryHandler(IValidator<ScanTextQuery> validator, IEnumerable<IEntityDetector> detectors)
    {
        // Валидатор обязателен: без него обработчик не сможет проверить входные данные.
        ArgumentNullException.ThrowIfNull(validator);

        // null-коллекция — ошибка вызова, а не пустой набор.
        ArgumentNullException.ThrowIfNull(detectors);

        // Сохраняем валидатор, который подставляет DI-контейнер или тест.
        _validator = validator;

        // Материализуем набор один раз, чтобы перечисление DI-коллекции не зависело от числа вызовов сценария.
        _detectors = detectors.ToArray();

        // Пустой набор означал бы успешное сканирование без проверок, поэтому это ошибка конфигурации.
        if (_detectors.Length == 0)
        {
            throw new ArgumentException("Нужен хотя бы один детектор сущностей.", nameof(detectors));
        }

        // null-элемент привёл бы к сбою во время сканирования; отклоняем его при создании обработчика.
        if (_detectors.Any(static detector => detector is null))
        {
            throw new ArgumentException("Набор детекторов не должен содержать null.", nameof(detectors));
        }

        // При неограниченном контексте хотя бы одного детектора сохраняем исходный сценарий целиком.
        if (_detectors.All(static detector => detector is IWindowDetector))
        {
            _scanner = new WindowScanner(_detectors.OfType<IWindowDetector>().ToArray());
        }
    }

    /// <summary>
    /// Асинхронно сканирует текст и возвращает нормализованные находки или ошибку валидации.
    /// </summary>
    /// <param name="query">Запрос с исходным текстом; не может быть <see langword="null"/>.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="ScannedTextDto"/> при успешном сканировании или <see cref="ValidationFailed"/><br/>
    /// при отсутствующем, пробельном или слишком длинном тексте.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Валидатор пропустил запрос без текста, домен отклонил текст после успешной валидации,<br/>
    /// детектор вернул <see langword="null"/> вместо списка находок или вернул находку с невалидным диапазоном,<br/>
    /// диапазоном вне текста или разрезом суррогатной пары.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/> при проверке запроса,
    /// вызове детекторов или обработке находок. Отмена имеет приоритет над ошибками проверки.
    /// </exception>
    /// <remarks>
    /// Правила входа задаёт <see cref="ScanTextQueryValidator"/> через FluentValidation: непустой текст и предел длины.<br/>
    /// Исключения детекторов не перехватываются и не превращаются в частичный результат.<br/>
    /// Текст не нормализуется. Детекторы получают целую строку или срезы с контекстом.<br/>
    /// Ошибки валидации преобразуются в <see cref="ValidationFailed"/> с именами полей в camelCase.<br/>
    /// Доменные операции возвращают union-результаты; их отказы после успешной валидации означают<br/>
    /// нарушение внутреннего контракта и приводят к <see cref="InvalidOperationException"/> без исходного текста.
    /// </remarks>
    public async Task<ScanTextResult> HandleAsync(ScanTextQuery query, CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до валидации и любых обращений к детекторам.
        ArgumentNullException.ThrowIfNull(query);

        // Заранее отменённый вызов не должен доходить до валидации текста и вызова детекторов.
        cancellationToken.ThrowIfCancellationRequested();

        // Валидируем вход через FluentValidation; при ошибках не вызываем детекторы и возвращаем безопасный результат.
        ValidationResult validation = await _validator.ValidateAsync(query, cancellationToken).ConfigureAwait(false);

        // Последнее правило может запросить отмену одновременно с ошибкой поля.
        cancellationToken.ThrowIfCancellationRequested();
        if (!validation.IsValid)
        {
            return ValidationFailed.From(validation.Errors);
        }

        // Валидатор гарантирует непустой текст; null здесь возможен только при нарушении его контракта.
        string? text = query.Text;
        if (text is null)
        {
            throw new InvalidOperationException("Валидатор пропустил запрос без текста.");
        }

        // Делим только длинную строку после общей валидации. Малые запросы сохраняют прежний путь.
        if (_scanner is not null && text.Length > WindowScanner.Step)
        {
            return _scanner.Scan(text, cancellationToken);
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

            // Передаём детектору окно и токен отмены; возвращённый список не должен быть null.
            IReadOnlyList<Finding>? findings = await detector
                .DetectAsync(sourceText, cancellationToken)
                .ConfigureAwait(false);

            // Отмена, запрошенная во время работы детектора, важнее обработки его результата.
            cancellationToken.ThrowIfCancellationRequested();

            // null вместо списка — нарушение контракта порта; не считаем его пустым результатом.
            if (findings is null)
            {
                throw new InvalidOperationException("Детектор вернул отсутствующий список находок.");
            }

            // Все координаты запроса локальны для исходной строки.
            normalizer.Append(text, findings, cancellationToken);
        }

        return normalizer.Finish(cancellationToken);
    }
}
