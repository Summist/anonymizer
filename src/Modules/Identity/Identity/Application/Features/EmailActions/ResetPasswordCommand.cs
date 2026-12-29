using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.EmailActions;

/// <summary>
/// Установка пароля по одноразовой ссылке.
/// </summary>
/// <param name="Token">Значение из письма.</param>
/// <param name="NewPassword">Новый пароль без нормализации.</param>
[AllowAnonymous]
public sealed record ResetPasswordCommand(string Token, string NewPassword) : ICommand<Result<Unit, OperationError>>
{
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

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public ResetPasswordCommandValidator()
    {
        // Ограничиваем размер данных до проверки защиты ссылки.
        RuleFor(command => command.Token)
            .NotEmpty().MaximumLength(1024)
            .WithMessage("Недопустимая ссылка.");

        RuleFor(command => command.NewPassword)
            .Must(PasswordPolicy.IsValidCreation)
            .WithMessage($"Укажите новый пароль длиной от {PasswordPolicy.MinLength} до {PasswordPolicy.MaxLength} символов.");
    }
}

/// <summary>
/// Передаёт проверенные поля владельцу транзакции.
/// </summary>
/// <param name="service">Сервис одноразовых ссылок.</param>
internal sealed class ResetPasswordCommandHandler(IEmailActionService service)
    : ICommandHandler<ResetPasswordCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Выполняет команду после валидации.
    /// </summary>
    /// <param name="request">Проверенная команда.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        ResetPasswordCommand request,
        CancellationToken cancellationToken)
    {
        // Проверка состояния владельца выполняется в транзакции.
        return service.RedeemAsync(request.Token, request.NewPassword, cancellationToken);
    }
}
