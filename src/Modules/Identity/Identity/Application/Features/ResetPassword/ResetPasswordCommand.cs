using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.ResetPassword;

/// <summary>
/// Установка пароля по одноразовой ссылке.
/// </summary>
[AllowAnonymous]
public sealed record ResetPasswordCommand : ICommand<Result<Unit, OperationError>>
{
    /// <summary>
    /// Создаёт команду, оставляя проверку входных значений валидатору.
    /// </summary>
    /// <param name="token">Значение одноразовой ссылки из письма.</param>
    /// <param name="newPassword">Новый пароль без нормализации.</param>
    public ResetPasswordCommand(
        string? token,
        string? newPassword)
    {
        Token = token ?? string.Empty;
        NewPassword = newPassword ?? string.Empty;
    }

    /// <summary>
    /// Значение одноразовой ссылки из письма.
    /// </summary>
    public string Token { get; }

    /// <summary>
    /// Новый пароль без нормализации.
    /// </summary>
    public string NewPassword { get; }

    /// <summary>
    /// Скрывает поля команды.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // Стандартное представление записи раскрыло бы входные данные.
        return nameof(ResetPasswordCommand);
    }
}
