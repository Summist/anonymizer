using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.Logout;

/// <summary>
/// Завершает текущую сессию.
/// </summary>
[RequireAuthentication]
public sealed record LogoutCommand : ICommand<Result<Unit, OperationError>>;
