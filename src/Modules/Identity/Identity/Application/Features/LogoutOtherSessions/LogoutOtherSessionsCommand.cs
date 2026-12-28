using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.LogoutOtherSessions;

/// <summary>
/// Завершает остальные свои сессии.
/// </summary>
[RequireAuthentication]
public sealed record LogoutOtherSessionsCommand : ICommand<Result<Unit, OperationError>>;
