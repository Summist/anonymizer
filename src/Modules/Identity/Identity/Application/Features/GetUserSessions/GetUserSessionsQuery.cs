using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Features.GetUserSessions;

/// <summary>
/// Возвращает активные сессии указанного пользователя.
/// </summary>
/// <param name="UserId">Идентификатор пользователя.</param>
[RequirePermission(IdentityPermissions.Sessions.ReadOthers)]
public sealed record GetUserSessionsQuery(Guid UserId) : IQuery<Result<IReadOnlyList<SessionDto>, OperationError>>;
