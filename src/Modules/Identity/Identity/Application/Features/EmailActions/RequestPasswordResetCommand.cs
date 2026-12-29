using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Users.Rules;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.EmailActions;

/// <summary>
/// Запрос сброса пароля.
/// </summary>
/// <param name="Email">Адрес учётной записи.</param>
[AllowAnonymous]
public sealed record RequestPasswordResetCommand(string Email) : ICommand<Result<Unit, OperationError>>
{
    /// <summary>
    /// Скрывает поля команды.
    /// </summary>
    /// <returns>Только имя типа.</returns>
    public override string ToString()
    {
        // Стандартное представление записи раскрыло бы входные данные.
        return nameof(RequestPasswordResetCommand);
    }
}

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class RequestPasswordResetCommandValidator : AbstractValidator<RequestPasswordResetCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public RequestPasswordResetCommandValidator()
    {
        // Разрешаем пробелы по краям адреса, как при регистрации.
        RuleFor(command => command.Email)
            .Must(email =>
            {
                string address = EmailRules.Normalize(email);
                return address.Length <= EmailRules.MaxLength && EmailRules.IsValidFormat(address);
            })
            .WithMessage("Укажите допустимый адрес электронной почты.");
    }
}

/// <summary>
/// Передаёт проверенные поля владельцу транзакции.
/// </summary>
/// <param name="service">Сервис одноразовых ссылок.</param>
internal sealed class RequestPasswordResetCommandHandler(IEmailActionService service)
    : ICommandHandler<RequestPasswordResetCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Выполняет команду после валидации.
    /// </summary>
    /// <param name="request">Проверенная команда.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        RequestPasswordResetCommand request,
        CancellationToken cancellationToken)
    {
        // Проверка состояния владельца выполняется в транзакции.
        return service.RequestAsync(request.Email, passwordReset: true, cancellationToken);
    }
}
