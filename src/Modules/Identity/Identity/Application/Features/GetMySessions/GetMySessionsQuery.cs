using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Sessions;

namespace Anonymizer.Identity.Application.Features.GetMySessions;

/// <summary>
/// Возвращает активные сессии владельца.
/// </summary>
[RequireAuthentication]
public sealed record GetMySessionsQuery : IQuery<Result<IReadOnlyList<SessionDto>, OperationError>>;
