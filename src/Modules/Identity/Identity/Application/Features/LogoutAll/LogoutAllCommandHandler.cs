using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.LogoutAll;

/// <summary>
/// Завершает все свои сессии через порт модуля.
/// </summary>
internal sealed class LogoutAllCommandHandler
    : ICommandHandler<LogoutAllCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Порт отзыва серверных сессий.
    /// </summary>
    private readonly ISessionRevocationService _sessions;

    /// <summary>
    /// Создаёт обработчик завершения всех собственных сессий.
    /// </summary>
    /// <param name="sessions">Порт отзыва серверных сессий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public LogoutAllCommandHandler(ISessionRevocationService sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
    }

    /// <summary>
    /// Завершает все свои сессии.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        LogoutAllCommand request,
        CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);

        return _sessions.LogoutAllAsync(
            keepCurrent: false,
            cancellationToken);
    }
}
