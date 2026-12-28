using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Authorization;

namespace Anonymizer.Identity.Application.Features.RevokeUserSessions;

/// <summary>
/// Завершает все сессии другого пользователя.
/// </summary>
/// <param name="UserId">Идентификатор пользователя.</param>
[RequirePermission(IdentityPermissions.Sessions.RevokeOthers)]
public sealed record RevokeUserSessionsCommand(Guid UserId) : ICommand<Result<Unit, OperationError>>;
