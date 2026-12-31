using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.RequestEmailConfirmation;

/// <summary>
/// Запрос подтверждения адреса.
/// </summary>
[AllowAnonymous]
public sealed record RequestEmailConfirmationCommand : ICommand<Result<Unit, OperationError>>
{
    /// <summary>
    /// Создаёт команду, оставляя проверку входных значений валидатору.
    /// </summary>
    /// <param name="email">Адрес учётной записи.</param>
    public RequestEmailConfirmationCommand(string? email)
    {
        Email = email ?? string.Empty;
    }

    /// <summary>
    /// Адрес учётной записи.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Скрывает поля команды.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // Стандартное представление записи раскрыло бы входные данные.
        return nameof(RequestEmailConfirmationCommand);
    }
}
