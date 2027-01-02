using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Обрабатывает запрос сканирования текста: вызывает детекторы и нормализует находки.
/// </summary>
/// <remarks>
/// Сценарий работает с одним полным текстом в памяти и не читает файлы, не обращается к БД и не сохраняет состояние.<br/>
/// Входные данные проверяет общий <c>ValidationDecorator</c> до вызова обработчика; сюда запрос попадает только после успешной проверки.<br/>
/// Авторизацию, валидацию и преобразование результата выполняет общий конвейер; обработчик возвращает только бизнес-DTO.<br/>
/// Детекторы вызываются последовательно; сбой любого из них прерывает сценарий без частичного результата.<br/>
/// Находки проверяются относительно переданного текста, дубликаты удаляются, пересечения сохраняются для ревью.<br/>
/// Нарушение контракта детектора или домена после успешной валидации — техническая ошибка, а не бизнес-отказ.<br/>
/// При ограниченном контексте всех детекторов длинная строка обрабатывается с перекрытием по границам частей.
/// </remarks>
public sealed class ScanTextQueryHandler : IQueryHandler<ScanTextQuery, ScannedTextDto>
{
    private readonly TextScanner _scanner;

    /// <summary>
    /// Создаёт обработчик для набора зарегистрированных детекторов.
    /// </summary>
    public ScanTextQueryHandler(IEnumerable<IEntityDetector> detectors)
    {
        // Общий алгоритм не зависит от того, пришёл текст из запроса или из фонового задания.
        _scanner = new TextScanner(detectors);
    }

    /// <summary>
    /// Асинхронно сканирует текст и возвращает нормализованные находки.
    /// </summary>
    /// <param name="query">Проверенный запрос с исходным текстом; не может быть <see langword="null"/>.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Безопасный DTO с нормализованными находками; пустой список означает отсутствие находок.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Обработчик получил запрос без текста в обход валидации, домен отклонил текст после успешной валидации,<br/>
    /// детектор вернул <see langword="null"/> вместо списка находок или вернул находку с невалидным диапазоном,<br/>
    /// диапазоном вне текста или разрезом суррогатной пары.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/> до или во время вызова детекторов либо обработки находок.
    /// </exception>
    /// <remarks>
    /// Обработчик не проверяет FluentValidation и не вызывает валидатор: вход уже проверен декоратором конвейера.<br/>
    /// Внешний <c>Result&lt;ScannedTextDto, PipelineError&gt;</c> формирует адаптер; здесь исключения не перехватываются.<br/>
    /// Исключения детекторов не перехватываются и не превращаются в частичный результат.<br/>
    /// Текст не нормализуется. Детекторы получают целую строку или срезы с контекстом.<br/>
    /// Доменные операции возвращают union-результаты; их отказы после успешной валидации означают<br/>
    /// нарушение внутреннего контракта и приводят к <see cref="InvalidOperationException"/> без исходного текста.
    /// </remarks>
    public async Task<ScannedTextDto> HandleAsync(
        ScanTextQuery query,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до любых обращений к детекторам.
        ArgumentNullException.ThrowIfNull(query);

        // Заранее отменённый вызов не должен доходить до вызова детекторов и обработки текста.
        cancellationToken.ThrowIfCancellationRequested();

        // Валидатор конвейера гарантирует непустой текст; null здесь возможен только при прямом обходе конвейера.
        string? text = query.Text;

        if (text is null)
        {
            throw new InvalidOperationException("Обработчик получил запрос без текста после успешной валидации.");
        }

        // Внешний запрос всегда сканирует все категории.
        return await _scanner.ScanAsync(text, null, cancellationToken).ConfigureAwait(false);
    }
}
