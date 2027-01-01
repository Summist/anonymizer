namespace Anonymizer.Notifications.Application.Abstractions.Emails;

/// <summary>
/// Формирует тему и текст письма по типизированной модели шаблона.
/// </summary>
/// <typeparam name="TModel">Тип данных, необходимых для заполнения шаблона.</typeparam>
public interface IEmailTemplateRenderer<in TModel>
    where TModel : class
{
    /// <summary>
    /// Подставляет данные модели в шаблон письма.
    /// </summary>
    /// <param name="model">Данные для формирования темы и текста.</param>
    /// <param name="cancellationToken">Токен отмены формирования письма.</param>
    /// <returns>Тема, текст и необязательная разметка для проверки при создании письма.</returns>
    /// <remarks>
    /// Получателя определяет вызывающий код. Формирование содержимого не ставит письмо
    /// в очередь и не отправляет его. Технические сбои передаются исключениями.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// Параметр <paramref name="model"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<RenderedEmail> RenderAsync(
        TModel model,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержит тему и версии письма, сформированные по шаблону.
/// </summary>
/// <param name="Subject">Тема письма.</param>
/// <param name="TextBody">Текст письма без разметки.</param>
/// <param name="HtmlBody">Дополнительная версия с разметкой.</param>
public sealed record RenderedEmail(
    string Subject,
    string TextBody,
    string? HtmlBody = null)
{
    /// <summary>
    /// Возвращает описание результата без темы и текста письма.
    /// </summary>
    /// <returns>Имя типа результата.</returns>
    public override string ToString()
    {
        // Любое поле может содержать персональные данные.
        return nameof(RenderedEmail);
    }
}
