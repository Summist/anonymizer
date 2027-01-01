using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.ChangePassword;

/// <summary>
/// Смена пароля владельца текущей сессии.
/// </summary>
[RequireAuthentication]
public sealed record ChangePasswordCommand : ICommand<Result<Unit, OperationError>>
{
    /// <summary>
    /// Сохраняет оба пароля без нормализации.
    /// </summary>
    /// <param name="currentPassword">Текущий пароль для проверки хеша.</param>
    /// <param name="newPassword">Новый пароль для установки.</param>
    public ChangePasswordCommand(
        string? currentPassword,
        string? newPassword)
    {
        // Отсутствие значения обрабатывает валидатор, пробелы значимы для хеша.
        CurrentPassword = currentPassword ?? string.Empty;
        NewPassword = newPassword ?? string.Empty;
    }

    /// <summary>
    /// Текущий пароль.
    /// </summary>
    public string CurrentPassword { get; }

    /// <summary>
    /// Новый пароль.
    /// </summary>
    public string NewPassword { get; }

    /// <summary>
    /// Возвращает безопасное представление команды.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // Стандартное представление записи раскрыло бы оба пароля.
        return nameof(ChangePasswordCommand);
    }
}
