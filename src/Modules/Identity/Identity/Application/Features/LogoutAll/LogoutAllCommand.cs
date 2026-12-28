using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.LogoutAll;

/// <summary>
/// Завершает все свои сессии.
/// </summary>
[RequireAuthentication]
public sealed record LogoutAllCommand : ICommand<Result<Unit, OperationError>>;
