using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.Identity.Application.Features.GetCurrentUser;

/// <summary>
/// Запрашивает данные текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Запрос не содержит параметров: идентификатор пользователя определяется через<br/>
/// <c>ICurrentUser</c> в обработчике и не может быть подменён клиентом.
/// </remarks>
public sealed record GetCurrentUserQuery : IQuery<GetCurrentUserResult>;
