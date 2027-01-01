using Npgsql;

namespace Anonymizer.Web.Api.Endpoints.Health;

/// <summary>
/// Регистрирует HTTP-эндпоинты проверки здоровья хоста.
/// </summary>
public static partial class HealthEndpoints
{
    private static readonly TimeSpan _readinessTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Добавляет в маршрутизацию <c>GET /health/live</c> и <c>GET /health/ready</c>.
    /// </summary>
    /// <param name="endpoints">Построитель маршрутов приложения.</param>
    /// <returns>Тот же построитель для продолжения настройки маршрутов.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoints"/> равен <see langword="null"/>.</exception>
    /// <remarks>
    /// Эндпоинты регистрируются отдельной группой и не привязаны к политикам ограничения частоты запросов.<br/>
    /// <c>/health/live</c> не обращается к внешним зависимостям, а <c>/health/ready</c> проверяет PostgreSQL.
    /// </remarks>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Проверяем аргумент до регистрации маршрутов, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(endpoints);

        // Диагностика не должна зависеть от наличия и состояния сессии в браузере.
        RouteGroupBuilder health = endpoints.MapGroup("/health")
            .WithTags("Health")
            .AllowAnonymous();

        // Liveness отвечает без обращения к БД и сообщает только состояние процесса.
        health.MapGet(
            "/live",
            HandleLive)
            .WithName("HealthLive")
            .Produces<HealthResponse>(StatusCodes.Status200OK);

        // Readiness проверяет PostgreSQL и при отказе возвращает безопасный ответ 503.
        health.MapGet(
            "/ready",
            HandleReadyAsync)
            .WithName("HealthReady")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

        // Возвращаем построитель, чтобы вызывающий код мог продолжить регистрацию маршрутов.
        return endpoints;
    }

    /// <summary>
    /// Возвращает ответ liveness без обращения к внешним зависимостям.
    /// </summary>
    /// <returns>Результат <c>200 OK</c> с состоянием <c>ok</c>.</returns>
    private static IResult HandleLive()
    {
        // Процесс обработал запрос, поэтому liveness всегда успешен независимо от состояния БД.
        return Results.Ok(new HealthResponse(HealthStatus.Ok));
    }

    /// <summary>
    /// Проверяет доступность PostgreSQL запросом <c>SELECT 1</c> с ограничением времени.
    /// </summary>
    /// <param name="dataSource">Источник данных PostgreSQL из DI.</param>
    /// <param name="httpContext">Текущий HTTP-контекст для учёта отмены запроса клиентом.</param>
    /// <param name="loggerFactory">Фабрика логгеров для безопасной фиксации отказа проверки.</param>
    /// <returns>Результат <c>200 OK</c> при успехе или <c>503 Service Unavailable</c> при отказе.</returns>
    /// <remarks>
    /// Лимит в две секунды ограничивает и ожидание операции через <see cref="Task.WaitAsync(CancellationToken)"/>:<br/>
    /// провайдер может не прервать рукопожатие по токену, и тогда запрос всё равно завершится вовремя.
    /// </remarks>
    private static async Task<IResult> HandleReadyAsync(
        NpgsqlDataSource dataSource,
        HttpContext httpContext,
        ILoggerFactory loggerFactory)
    {
        // Связываем отмену клиентом с собственным лимитом, чтобы проверка не висела дольше двух секунд.
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(httpContext.RequestAborted);
        timeoutSource.CancelAfter(_readinessTimeout);

        // Категория логгера совпадает с полным именем типа эндпоинтов, хотя сам тип статический.
        ILogger logger = loggerFactory.CreateLogger(typeof(HealthEndpoints).FullName ?? nameof(HealthEndpoints));

        // Запускаем проверку и ограничиваем ожидание её результата тем же токеном таймаута и отмены.
        Task readinessTask = CheckDatabaseAsync(
            dataSource,
            timeoutSource.Token);

        try
        {
            await readinessTask.WaitAsync(timeoutSource.Token);

            // Успешный SELECT 1 означает, что PostgreSQL принимает соединения и выполняет запросы.
            return Results.Ok(new HealthResponse(HealthStatus.Ok));
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            // Клиент уже отключился: ответ писать некуда, отдаём отмену наверх без ложного 503.
            throw;
        }
        catch (OperationCanceledException exception)
        {
            // Сработал собственный таймаут проверки; клиент получает безопасный 503.
            return CreateFailureResult(
                logger,
                exception);
        }
        catch (NpgsqlException exception)
        {
            // Ошибка подключения или запроса не раскрывается клиенту и не попадает в лог целиком.
            return CreateFailureResult(
                logger,
                exception);
        }
        catch (TimeoutException exception)
        {
            // Некоторые таймауты провайдер может отдать отдельным исключением; ответ тот же.
            return CreateFailureResult(
                logger,
                exception);
        }
        finally
        {
            // Если ожидание прервано раньше операции, её возможная ошибка всё равно должна быть замечена.
            if (!readinessTask.IsCompleted)
            {
                ObserveFault(readinessTask);
            }
        }
    }

    /// <summary>
    /// Открывает соединение PostgreSQL и выполняет <c>SELECT 1</c>.
    /// </summary>
    /// <param name="dataSource">Источник данных PostgreSQL из DI.</param>
    /// <param name="cancellationToken">Токен отмены открытия соединения и запроса.</param>
    /// <returns>Задача выполнения проверочного запроса.</returns>
    private static async Task CheckDatabaseAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        // Открываем соединение из пула и выполняем простой запрос, не раскрывая данные БД.
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            "SELECT 1",
            connection);

        await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>
    /// Наблюдает возможную ошибку фоновой операции, ожидание которой уже завершилось по таймауту или отмене.
    /// </summary>
    /// <param name="task">Задача, которая может завершиться ошибкой позже.</param>
    private static void ObserveFault(Task task)
    {
        // Продолжение только для ошибки помечает исключение наблюдённым и не создаёт необработанных задач.
        _ = task.ContinueWith(
            static completedTask =>
            {
                // Чтение свойства Exception помечает ошибку фоновой задачи как наблюдённую.
                _ = completedTask.Exception;
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Логирует безопасную причину отказа и создаёт ответ о недоступности PostgreSQL.
    /// </summary>
    /// <param name="logger">Логгер, в который пишется предупреждение.</param>
    /// <param name="exception">Исключение проверки, из которого берётся только тип.</param>
    /// <returns>Результат <c>503 Service Unavailable</c> без деталей исключения и строки подключения.</returns>
    private static IResult CreateFailureResult(
        ILogger logger,
        Exception exception)
    {
        // В лог попадает только тип исключения: без сообщения, стека и строки подключения.
        LogReadinessFailed(
            logger,
            exception.GetType().Name);

        // В тело попадает только обобщённый статус, чтобы не раскрывать адреса, учётные данные и стек.
        return Results.Json(
            new HealthResponse(HealthStatus.Unavailable),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// Записывает безопасное предупреждение о неудачной проверке готовности PostgreSQL.
    /// </summary>
    /// <param name="logger">Логгер, в который пишется предупреждение.</param>
    /// <param name="failureType">Имя типа исключения без сообщения и стектрейса.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Проверка готовности PostgreSQL не пройдена: {FailureType}.")]
    private static partial void LogReadinessFailed(
        ILogger logger,
        string failureType);
}
