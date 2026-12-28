using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.RevokeSession;

/// <summary>
/// Завершает выбранную сессию владельца.
/// </summary>
/// <param name="SessionId">Идентификатор сессии.</param>
[RequireAuthentication]
public sealed record RevokeSessionCommand(Guid SessionId) : ICommand<Result<Unit, OperationError>>;
