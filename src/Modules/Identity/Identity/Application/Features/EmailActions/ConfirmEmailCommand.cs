using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

namespace Anonymizer.Identity.Application.Features.EmailActions;

/// <summary>
/// Подтверждение адреса.
/// </summary>
/// <param name="Token">Значение из письма.</param>
[AllowAnonymous]
public sealed record ConfirmEmailCommand(string Token) : ICommand<Result<Unit, OperationError>>
{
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

/// <summary>
/// Проверка входных полей без обращения к учётной записи.
/// </summary>
internal sealed class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    /// <summary>
    /// Настраивает ограничения ввода.
    /// </summary>
    public ConfirmEmailCommandValidator()
    {
        // Ограничиваем размер данных до проверки защиты ссылки.
        RuleFor(command => command.Token)
            .NotEmpty().MaximumLength(1024)
            .WithMessage("Недопустимая ссылка.");
    }
}

/// <summary>
/// Передаёт проверенные поля владельцу транзакции.
/// </summary>
/// <param name="service">Сервис одноразовых ссылок.</param>
internal sealed class ConfirmEmailCommandHandler(IEmailActionService service)
    : ICommandHandler<ConfirmEmailCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Выполняет команду после валидации.
    /// </summary>
    /// <param name="request">Проверенная команда.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Результат операции.</returns>
    public Task<Result<Unit, OperationError>> HandleAsync(
        ConfirmEmailCommand request,
        CancellationToken cancellationToken)
    {
        // Проверка состояния владельца выполняется в транзакции.
        return service.RedeemAsync(request.Token, newPassword: null, cancellationToken);
    }
}
