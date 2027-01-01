using Anonymizer.Identity.Contracts.Authentication;
namespace Anonymizer.Anonymization.Presentation.Hubs;

/// <summary>
/// Хранит только временные подключения и проверенные подписки владельца в текущем процессе.
/// </summary>
internal sealed class WorkflowConnectionRegistry
{
    /// <summary>
    /// Общий предел активных подключений хаба.
    /// </summary>
    private const int MaxConnections = 1024;

    /// <summary>
    /// Предел подключений одного владельца.
    /// </summary>
    private const int MaxConnectionsPerOwner = 8;

    /// <summary>
    /// Предел подписок одного подключения.
    /// </summary>
    private const int MaxSubscriptionsPerConnection = 16;

    /// <summary>
    /// Блокировка изменений реестра подключений.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// Реестр активных проверенных подключений.
    /// </summary>
    private readonly Dictionary<string, WorkflowConnection> _connections = new(StringComparer.Ordinal);

    /// <summary>
    /// Монотонный источник времени для лимитов.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Подключает монотонный источник времени для ограничения вызовов через сокет.
    /// </summary>
    public WorkflowConnectionRegistry(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Ограничивает число подключений пользователя и сохраняет контекст до отключения сокета.
    /// </summary>
    internal bool TryConnect(WorkflowConnection connection)
    {
        lock (_gate)
        {
            if (_connections.Count >= MaxConnections ||
                _connections.Values.Count(value => value.OwnerId == connection.OwnerId) >= MaxConnectionsPerOwner)
            {
                return false;
            }

            return _connections.TryAdd(
                connection.ConnectionId,
                connection);
        }
    }

    /// <summary>
    /// Возвращает запись только для существующего подключения.
    /// </summary>
    internal WorkflowConnection? Get(string connectionId)
    {
        lock (_gate)
        {
            return _connections.GetValueOrDefault(connectionId);
        }
    }

    /// <summary>
    /// Ограничивает повторные вызовы хаба независимо от HTTP-ограничителя.
    /// </summary>
    internal bool TryInvoke(WorkflowConnection connection)
    {
        lock (_gate)
        {
            return ReferenceEquals(
                       _connections.GetValueOrDefault(connection.ConnectionId),
                       connection) &&
                   connection.TryInvoke(_timeProvider);
        }
    }

    /// <summary>
    /// Регистрирует прошедшую проверку владельца подписку с ограничением количества.
    /// </summary>
    internal bool TrySubscribe(
        WorkflowConnection connection,
        Guid jobId)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(
                _connections.GetValueOrDefault(connection.ConnectionId),
                connection))
            {
                return false;
            }

            if (connection.Subscriptions.Contains(jobId))
            {
                return true;
            }

            if (connection.Subscriptions.Count >= MaxSubscriptionsPerConnection)
            {
                return false;
            }

            return connection.Subscriptions.Add(jobId);
        }
    }

    /// <summary>
    /// Убирает подписку текущего подключения, если она существует.
    /// </summary>
    internal void Unsubscribe(
        string connectionId,
        Guid jobId)
    {
        lock (_gate)
        {
            if (_connections.TryGetValue(
                connectionId,
                out WorkflowConnection? connection))
            {
                connection.Subscriptions.Remove(jobId);
            }
        }
    }

    /// <summary>
    /// Создаёт снимок только подписчиков указанного владельца и задания.
    /// </summary>
    internal WorkflowConnection[] Find(
        Guid ownerId,
        Guid jobId)
    {
        lock (_gate)
        {
            return _connections.Values
                .Where(connection => connection.OwnerId == ownerId && connection.Subscriptions.Contains(jobId))
                .ToArray();
        }
    }

    /// <summary>
    /// Повторно проверяет наличие подписки после асинхронной валидации сессии.
    /// </summary>
    internal bool IsSubscribed(
        WorkflowConnection connection,
        Guid jobId)
    {
        lock (_gate)
        {
            return ReferenceEquals(
                       _connections.GetValueOrDefault(connection.ConnectionId),
                       connection) &&
                   connection.Subscriptions.Contains(jobId);
        }
    }

    /// <summary>
    /// Удаляет все подписки закрытого подключения и освобождает его токен.
    /// </summary>
    internal void Disconnect(string connectionId)
    {
        lock (_gate)
        {
            _connections.Remove(connectionId);
        }
    }

    /// <summary>
    /// Немедленно отключает соединение с отозванной или недействительной сессией.
    /// </summary>
    internal void Revoke(WorkflowConnection connection)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(
                _connections.GetValueOrDefault(connection.ConnectionId),
                connection))
            {
                return;
            }

            _connections.Remove(connection.ConnectionId);
        }

        connection.Abort();
    }
}

/// <summary>
/// Содержит только состояние одного защищённого WebSocket-подключения.
/// </summary>
/// <remarks>
/// Токен удерживается только в памяти до отключения для повторной проверки сессии.
/// Никогда не сериализуется и не передаётся в журнал.
/// </remarks>
internal sealed class WorkflowConnection
{
    /// <summary>
    /// Предельное число вызовов хаба за минуту.
    /// </summary>
    private const int MaxInvocationsPerMinute = 60;

    /// <summary>
    /// Действие закрытия недоверенного подключения.
    /// </summary>
    private readonly Action _abort;

    /// <summary>
    /// Начало монотонного окна ограничения вызовов.
    /// </summary>
    private long _windowStart;

    /// <summary>
    /// Число вызовов подключения в текущем окне.
    /// </summary>
    private int _invocationCount;

    /// <summary>
    /// Создаёт запись после подтверждения личности сервером.
    /// </summary>
    internal WorkflowConnection(
        string connectionId,
        IIdentitySessionHandle session,
        Action abort)
    {
        ConnectionId = connectionId;
        Session = session;
        _abort = abort;
    }

    internal string ConnectionId { get; }

    internal Guid OwnerId => Session.UserId;

    internal Guid SessionId => Session.SessionId;

    internal IIdentitySessionHandle Session { get; }

    // Коллекция читается и изменяется исключительно под блокировкой реестра.
    internal HashSet<Guid> Subscriptions { get; } = [];

    /// <summary>
    /// Учитывает вызов в монотонном минутном окне под блокировкой реестра.
    /// </summary>
    internal bool TryInvoke(TimeProvider timeProvider)
    {
        long now = timeProvider.GetTimestamp();

        if (_invocationCount == 0 || timeProvider.GetElapsedTime(
                _windowStart,
                now) >= TimeSpan.FromMinutes(1))
        {
            _windowStart = now;
            _invocationCount = 0;
        }

        if (_invocationCount >= MaxInvocationsPerMinute)
        {
            return false;
        }

        _invocationCount++;

        return true;
    }

    /// <summary>
    /// Закрывает недоверенное или отозванное подключение.
    /// </summary>
    internal void Abort()
    {
        _abort();
    }

    public override string ToString()
    {
        return "WorkflowConnection";
    }
}
