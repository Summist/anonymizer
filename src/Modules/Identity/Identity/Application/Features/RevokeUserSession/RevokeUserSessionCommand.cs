using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Authorization;

namespace Anonymizer.Identity.Application.Features.RevokeUserSession;

/// <summary>
/// Завершает выбранную сессию другого пользователя.
/// </summary>
/// <param name="UserId">Идентификатор пользователя.</param>
/// <param name="SessionId">Идентификатор сессии.</param>
[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]
public sealed record RevokeUserSessionCommand(
    Guid UserId,
    Guid SessionId) : ICommand<Result<Unit, OperationError>>;
