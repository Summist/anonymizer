using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Extensions;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Domain.Errors;

namespace Anonymizer.Identity.Application.Features.GetMySessions;

/// <summary>
/// Возвращает активные сессии владельца через порт модуля.
/// </summary>
internal sealed class GetMySessionsQueryHandler
    : IQueryHandler<GetMySessionsQuery, Result<IReadOnlyList<SessionDto>, OperationError>>
{
    /// <summary>
    /// Порт чтения активных сессий.
    /// </summary>
    private readonly ISessionReader _sessions;

    /// <summary>
    /// Доверенный текущий пользователь.
    /// </summary>
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Создаёт обработчик чтения собственных сессий.
    /// </summary>
    /// <param name="sessions">Порт чтения активных сессий.</param>
    /// <param name="currentUser">Доверенный текущий пользователь.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public GetMySessionsQueryHandler(
        ISessionReader sessions,
        ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(currentUser);

        _sessions = sessions;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Возвращает активные сессии владельца.
    /// </summary>
    /// <param name="request">Входные данные сценария.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции или безопасный отказ.</returns>
    public Task<Result<IReadOnlyList<SessionDto>, OperationError>> HandleAsync(
        GetMySessionsQuery request,
        CancellationToken cancellationToken)
    {
        // Владелец собственного списка определяется доверенным контекстом, а не входными данными.
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        if (!_currentUser.UserId.TryGetNonEmpty(out Guid userId))
        {
            return Task.FromResult<Result<IReadOnlyList<SessionDto>, OperationError>>(
                new OperationError(
                    IdentityErrorCodes.SessionUnavailable,
                    "Операция с сессиями недоступна."));
        }

        // Сервис повторно проверяет доступ и актуальность сессии внутри транзакции.
        return _sessions.ReadAsync(
            userId,
            cancellationToken);
    }
}
