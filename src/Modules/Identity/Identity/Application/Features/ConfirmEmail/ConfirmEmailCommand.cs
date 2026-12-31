using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.ConfirmEmail;

/// <summary>
/// Подтверждение адреса.
/// </summary>
[AllowAnonymous]
public sealed record ConfirmEmailCommand : ICommand<Result<Unit, OperationError>>
{
    /// <summary>
    /// Создаёт команду, оставляя проверку входных значений валидатору.
    /// </summary>
    /// <param name="token">Значение одноразовой ссылки из письма.</param>
    public ConfirmEmailCommand(string? token)
    {
        Token = token ?? string.Empty;
    }

    /// <summary>
    /// Значение одноразовой ссылки из письма.
    /// </summary>
    public string Token { get; }

    /// <summary>
    /// Скрывает поля команды.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // Стандартное представление записи раскрыло бы входные данные.
        return nameof(ConfirmEmailCommand);
    }
}
