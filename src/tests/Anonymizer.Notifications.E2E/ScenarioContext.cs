using System.Net;
using System.Text.Json;

using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Notifications.E2E;

/// <summary>
/// Предоставляет сценариям доступ к конвейерам, очередям и внутренним адресам стенда.
/// </summary>
internal sealed class ScenarioContext
{
    /// <summary>
    /// Адрес тестового получателя.
    /// </summary>
    internal const string Email = "member@example.test";

    /// <summary>
    /// Исходный пароль тестовой учётной записи.
    /// </summary>
    internal const string Password = "member-test-password";

    /// <summary>
    /// Пароль тестовой учётной записи после сброса.
    /// </summary>
    internal const string NewPassword = "another-member-password";

    /// <summary>
    /// Область зависимостей текущего этапа.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    /// Клиент приложения с доверенным сертификатом стенда.
    /// </summary>
    private readonly HttpClient _api;

    /// <summary>
    /// Клиент тестового почтового ящика.
    /// </summary>
    private readonly HttpClient _mailpit;

    /// <summary>
    /// Создаёт окружение одного этапа проверки.
    /// </summary>
    /// <param name="services">Зависимости модулей.</param>
    /// <param name="api">Клиент приложения.</param>
    /// <param name="mailpit">Клиент почтового ящика.</param>
    /// <param name="token">Общий срок выполнения этапа.</param>
    internal ScenarioContext(
        IServiceProvider services,
        HttpClient api,
        HttpClient mailpit,
        CancellationToken token)
    {
        // Контексты используются для проверки сохранённого состояния между запросами.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(mailpit);

        _services = services;
        _api = api;
        _mailpit = mailpit;
        Token = token;

        Identity = services.GetRequiredService<IdentityDbContext>();
        Notifications = services.GetRequiredService<NotificationsDbContext>();
    }

    /// <summary>
    /// Учётные записи и исходящие события.
    /// </summary>
    internal IdentityDbContext Identity { get; }

    /// <summary>
    /// Квитанции и почтовая очередь.
    /// </summary>
    internal NotificationsDbContext Notifications { get; }

    /// <summary>
    /// Отмена по истечении времени этапа.
    /// </summary>
    internal CancellationToken Token { get; }

    /// <summary>
    /// Останавливает проверку с безопасным описанием причины.
    /// </summary>
    /// <param name="condition">Условие успешной проверки.</param>
    /// <param name="message">Описание без значений из запроса и письма.</param>
    /// <exception cref="InvalidOperationException">Условие не выполнено.</exception>
    internal static void Require(
        bool condition,
        string message)
    {
        // Не выводим тела ответов и исключения внешних служб.
        if (!condition)
        {
            Console.Error.WriteLine(message);

            throw new InvalidOperationException(message);
        }
    }

    /// <summary>
    /// Вызывает конвейер команды в отдельной области зависимостей.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип результата обработчика.</typeparam>
    /// <param name="command">Данные сценария.</param>
    /// <returns>Результат обработчика.</returns>
    /// <exception cref="InvalidOperationException">Конвейер отклонил команду.</exception>
    internal async Task<TResult> SendAsync<TCommand, TResult>(TCommand command)
        where TCommand : ICommand<TResult>
    {
        // Каждая команда получает собственный контекст базы данных.
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        IPipeline<TCommand, Result<TResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<TCommand, Result<TResult, PipelineError>>>();

        Result<TResult, PipelineError> result = await pipeline.ExecuteAsync(
            command,
            Token);

        return result.Value is TResult value ? value : throw new InvalidOperationException("Команда отклонена.");
    }

    /// <summary>
    /// Проверяет доступ к ресурсу с текущими cookie браузера.
    /// </summary>
    /// <param name="path">Относительный путь ресурса.</param>
    /// <param name="expected">Ожидаемый код ответа.</param>
    /// <returns>Задача проверки ответа.</returns>
    internal async Task GetAsync(
        string path,
        HttpStatusCode expected)
    {
        // Тело профиля содержит личные данные и не должно попадать в журнал.
        using HttpResponseMessage response = await _api.GetAsync(
            path,
            Token);

        Require(
            response.StatusCode == expected,
            $"Для {path} ожидался код {(int)expected}, получен {(int)response.StatusCode}.");
    }

    /// <summary>
    /// Отправляет команду с защитой от подделки запроса и проверяет код ответа.
    /// </summary>
    /// <typeparam name="T">Тип данных запроса.</typeparam>
    /// <param name="path">Относительный путь действия.</param>
    /// <param name="body">Данные команды или <see langword="null"/> для запроса без тела.</param>
    /// <param name="expected">Ожидаемый код ответа.</param>
    /// <returns>Задача проверки ответа.</returns>
    internal async Task PostAsync<T>(
        string path,
        T body,
        HttpStatusCode expected)
    {
        // Как и браузер, получаем токен перед отправкой, сохраняя cookie в том же клиенте.
        JsonElement csrf = await _api.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            Token);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            path)
        {
            Content = body is null ? null : JsonContent.Create(body)
        };

        request.Headers.Add(
            "X-CSRF-TOKEN",
            csrf.GetProperty("token").GetString());

        using HttpResponseMessage response = await _api.SendAsync(
            request,
            Token);

        Require(
            response.StatusCode == expected,
            $"Для {path} ожидался код {(int)expected}, получен {(int)response.StatusCode}.");
    }

    /// <summary>
    /// Ждёт сохранения результата фоновой операции в пределах срока этапа.
    /// </summary>
    /// <param name="condition">Проверка состояния очереди.</param>
    /// <returns>Задача ожидания нужного состояния.</returns>
    internal async Task WaitAsync(Func<Task<bool>> condition)
    {
        // Задержку повтора выбирает приложение, тест не меняет часы и сроки.
        while (!await condition())
        {
            await Task.Delay(
                TimeSpan.FromSeconds(1),
                Token);
        }
    }

    /// <summary>
    /// Ждёт завершения отправки и сверяет последнее письмо с записью очереди.
    /// </summary>
    /// <param name="count">Ожидаемое число писем.</param>
    /// <param name="subject">Ожидаемая тема.</param>
    /// <returns>Письмо из тестового ящика.</returns>
    internal async Task<JsonElement> ReadEmailAsync(
        int count,
        string subject)
    {
        // Старые письма для проверки очистки не входят в число доставленных.
        DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-1);
        await WaitAsync(async () => await Notifications.EmailMessages.CountAsync(
            mail => mail.CreatedAtUtc > since && mail.Status == EmailMessageStatus.Sent,
            Token) >= count);

        JsonElement list = await _mailpit.GetFromJsonAsync<JsonElement>(
            "api/v1/messages",
            Token);

        Require(
            list.GetProperty("total").GetInt32() == count,
            "Неверное количество доставленных писем.");

        JsonElement message = await _mailpit.GetFromJsonAsync<JsonElement>(
            "api/v1/message/latest",
            Token);
        JsonElement recipients = message.GetProperty("To");
        Require(
            recipients.GetArrayLength() == 1 && recipients[0].GetProperty("Address").GetString() == Email,
            "Неверный получатель письма.");
        Require(
            message.GetProperty("Subject").GetString() == subject,
            "Неожиданная тема письма.");

        return message;
    }

    /// <summary>
    /// Извлекает одноразовый токен из обеих версий письма и открывает страницу действия.
    /// </summary>
    /// <param name="count">Номер письма по порядку доставки.</param>
    /// <param name="subject">Тема письма.</param>
    /// <param name="path">Ожидаемый путь страницы.</param>
    /// <returns>Токен из фрагмента ссылки.</returns>
    internal async Task<string> ReadLinkAsync(
        int count,
        string subject,
        string path)
    {
        // Читаем ссылку только с ожидаемым адресом приложения.
        JsonElement message = await ReadEmailAsync(
            count,
            subject);
        string prefix = $"https://api:8443{path}#token=";
        string text = message.GetProperty("Text").GetString()!;
        string html = message.GetProperty("HTML").GetString()!;
        string link = text.Split('\n').Single(line => line.StartsWith(
            prefix,
            StringComparison.Ordinal)).Trim();

        Require(
            link.Length > prefix.Length && html.Contains(
                link,
                StringComparison.Ordinal),
            "Ссылки в двух версиях письма не совпадают.");

        // Фрагмент ссылки остаётся на клиенте до отправки формы.
        using HttpResponseMessage page = await _api.GetAsync(
            path,
            Token);

        Require(
            page.StatusCode == HttpStatusCode.OK,
            "Страница действия недоступна.");

        return link[prefix.Length..];
    }

    /// <summary>
    /// Читает все письма для сверки идентификаторов и проверки отсутствия токенов в журналах.
    /// </summary>
    /// <returns>Полученные сообщения.</returns>
    internal async Task<List<JsonElement>> ReadMailboxAsync()
    {
        // Получаем полные тексты по идентификаторам почтового сервера.
        JsonElement list = await _mailpit.GetFromJsonAsync<JsonElement>(
            "api/v1/messages",
            Token);

        Require(
            list.GetProperty("total").GetInt32() == 3,
            "Обнаружена потеря или повторная доставка письма.");

        var messages = new List<JsonElement>();

        foreach (JsonElement item in list.GetProperty("messages").EnumerateArray())
        {
            string id = item.GetProperty("ID").GetString()!;
            messages.Add(await _mailpit.GetFromJsonAsync<JsonElement>(
                $"api/v1/message/{id}",
                Token));
        }

        return messages;
    }
}
