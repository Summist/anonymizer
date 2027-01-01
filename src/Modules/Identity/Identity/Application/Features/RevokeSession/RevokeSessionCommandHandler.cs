using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RevokeSession;

/// <summary>
/// Завершает выбранную сессию владельца через порт модуля.
/// </summary>
internal sealed class RevokeSessionCommandHandler
    : ICommandHandler<RevokeSessionCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Порт отзыва серверных сессий.
    /// </summary>
    private readonly ISessionRevocationService _sessions;

    /// <summary>
    /// Создаёт обработчик завершения выбранной собственной сессии.
    /// </summary>
    /// <param name="sessions">Порт отзыва серверных сессий.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public RevokeSessionCommandHandler(ISessionRevocationService sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
    }

    /// <summary>
    /// Завершает выбранную сессию владельца.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        RevokeSessionCommand request,
        CancellationToken cancellationToken)
    {
        // Личность и принадлежность сессии устанавливает сервис внутри транзакции.
        ArgumentNullException.ThrowIfNull(request);

        return _sessions.RevokeAsync(
            request.SessionId,
            cancellationToken);
    }
}
