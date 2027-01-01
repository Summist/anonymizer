using System.Globalization;

using Microsoft.AspNetCore.Mvc.Razor;

namespace Anonymizer.Notifications.Infrastructure.Emails.Rendering;

/// <summary>
/// Предоставляет типизированной странице письма общие правила подготовки данных.
/// </summary>
/// <typeparam name="TModel">Прикладная модель одного сценария.</typeparam>
internal abstract class EmailPage<TModel> : RazorPage<TModel>
    where TModel : class
{
    /// <summary>
    /// Ограничение длины имени в приветствии.
    /// </summary>
    private const int MaxFirstNameLength = 100;

    /// <summary>
    /// Ограничение длины исходного значения до кодирования в ссылке.
    /// </summary>
    private const int MaxTokenLength = 2048;

    /// <summary>
    /// Тема письма и заголовок макета.
    /// </summary>
    internal abstract string Subject { get; }

    /// <summary>
    /// Краткое содержание для предварительного просмотра в почтовом клиенте.
    /// </summary>
    internal abstract string Message { get; }

    /// <summary>
    /// Текстовая версия письма без общей подписи.
    /// </summary>
    internal abstract string TextBody { get; }

    /// <summary>
    /// Проверенный адрес действия для писем со ссылкой.
    /// </summary>
    internal Uri? ActionEndpoint { get; init; }

    /// <summary>
    /// Подготавливает однострочное приветствие для обеих версий.
    /// </summary>
    /// <param name="firstName">Имя получателя.</param>
    /// <returns>Приветствие без предварительного кодирования.</returns>
    /// <exception cref="ArgumentException">Имя пустое, слишком длинное или содержит управляющие символы.</exception>
    protected static string Greet(string firstName)
    {
        // Экранирование выполняет страница при выводе в разметку, иначе в текст попадут сущности.
        if (firstName is null || firstName.Length > MaxFirstNameLength
            || string.IsNullOrWhiteSpace(firstName) || firstName.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Недопустимое имя для приветствия.",
                nameof(firstName));
        }

        return $"Здравствуйте, {firstName}!";
    }

    /// <summary>
    /// Получает время с явным обозначением часового пояса.
    /// </summary>
    /// <param name="time">Момент события или окончания действия ссылки.</param>
    /// <returns>Дата и время по всемирному времени.</returns>
    /// <exception cref="ArgumentException">Момент не задан.</exception>
    protected static string FormatTime(DateTimeOffset time)
    {
        // Результат не зависит от настроек машины, на которой работает обработчик.
        if (time == default)
        {
            throw new ArgumentException(
                "Не задано время для письма.",
                nameof(time));
        }

        return time.UtcDateTime.ToString(
            "dd.MM.yyyy HH:mm 'UTC'",
            CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Добавляет одноразовое значение к заранее проверенному адресу.
    /// </summary>
    /// <param name="token">Исходное значение для фрагмента ссылки.</param>
    /// <returns>Абсолютная ссылка на заданную операцию.</returns>
    /// <exception cref="ArgumentException">Значение отсутствует или нарушает ограничения.</exception>
    /// <exception cref="InvalidOperationException">Для страницы не настроен адрес действия.</exception>
    protected string CreateLink(string token)
    {
        // Фрагмент не попадает на сервер при открытии страницы.
        if (token is null || token.Length > MaxTokenLength
            || string.IsNullOrWhiteSpace(token) || token.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Недопустимое одноразовое значение.",
                nameof(token));
        }

        Uri endpoint = ActionEndpoint ?? throw new InvalidOperationException("Для письма не настроен адрес действия.");

        return $"{endpoint.AbsoluteUri}#token={Uri.EscapeDataString(token)}";
    }
}
