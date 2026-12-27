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
/// Окна и перекрытия для больших текстов появятся позже; порт уже принимает <see cref="SourceText"/> как окно.
/// </remarks>
public sealed class ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScanTextResult>
{
    private readonly IValidator<ScanTextQuery> _validator;
    private readonly IEntityDetector[] _detectors;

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
    /// Текст не нормализуется: детекторы получают исходную строку как окно с нулевым смещением.<br/>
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

        // Создаём окно над исходной строкой и явно разбираем оба варианта общего результата.
        SourceText sourceText = SourceText.Create(text) switch
        {
            // Валидатор и домен согласованы, поэтому успешный вариант становится рабочим окном сценария.
            SourceText createdText => createdText,
            // Отказ домена после успешной валидации означает нарушение внутреннего контракта; код причины безопасен.
            OperationError sourceError => throw new InvalidOperationException(
                $"Домен отклонил текст после успешной валидации: {sourceError.Code}.")
        };

        // Точные дубликаты убираем по значению доменной находки; пересекающиеся гипотезы сохраняем.
        var uniqueFindings = new HashSet<Finding>();
        var normalizedFindings = new List<Finding>();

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

            foreach (Finding finding in findings)
            {
                // Один детектор может вернуть большой список, проверяем отмену и внутри обхода.
                cancellationToken.ThrowIfCancellationRequested();

                // Проверяем диапазон относительно окна и границ суррогатных пар, не создавая строку с текстом.
                _ = sourceText.ValidateRange(finding.Range) switch
                {
                    // Подтверждённый доменом диапазон не меняется: в нормализованный результат идёт исходная находка.
                    TextRange validatedRange => validatedRange,
                    // Некорректный диапазон детектора — техническая ошибка; в диагностике остаётся только код причины.
                    OperationError rangeError => throw new InvalidOperationException(
                        $"Детектор вернул некорректный диапазон находки: {rangeError.Code}.")
                };

                // В нормализованный результат попадает только первое вхождение точной пары «диапазон + категория».
                if (uniqueFindings.Add(finding))
                {
                    normalizedFindings.Add(finding);
                }
            }
        }

        // Сортировка не принимает токен. Проверяем отмену до неё и перед выделением массива.
        cancellationToken.ThrowIfCancellationRequested();
        normalizedFindings.Sort(CompareFindings);
        cancellationToken.ThrowIfCancellationRequested();

        // Преобразуем доменные находки в безопасные DTO без исходного текста и сниппетов.
        var findingDtos = new FindingDto[normalizedFindings.Count];
        for (int index = 0; index < normalizedFindings.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Finding finding = normalizedFindings[index];
            findingDtos[index] = new FindingDto(
                finding.Range.Start,
                finding.Range.Length,
                finding.Category);
        }

        // Не возвращаем результат при отмене во время создания последней записи.
        cancellationToken.ThrowIfCancellationRequested();
        return new ScannedTextDto(findingDtos);
    }

    /// <summary>
    /// Сравнивает находки для детерминированного порядка результата.
    /// </summary>
    /// <param name="left">Первая сравниваемая находка.</param>
    /// <param name="right">Вторая сравниваемая находка.</param>
    /// <returns>
    /// Отрицательное число, если <paramref name="left"/> идёт раньше <paramref name="right"/>;<br/>
    /// ноль при равенстве; положительное число, если <paramref name="left"/> идёт позже.
    /// </returns>
    private static int CompareFindings(Finding left, Finding right)
    {
        // Сначала упорядочиваем по началу диапазона.
        int byStart = left.Range.Start.CompareTo(right.Range.Start);
        if (byStart != 0)
        {
            return byStart;
        }

        // При одинаковом начале более короткая находка идёт раньше.
        int byLength = left.Range.Length.CompareTo(right.Range.Length);
        if (byLength != 0)
        {
            return byLength;
        }

        // При совпадении диапазона порядок задаёт категория, чтобы результат был стабильным.
        return left.Category.CompareTo(right.Category);
    }
}
