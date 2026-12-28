using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.ChangePassword;

/// <summary>Делегирует атомарную смену пароля после авторизации и валидации.</summary>
/// <param name="service">Сервис смены пароля владельца сессии.</param>
internal sealed class ChangePasswordCommandHandler(IChangePasswordService service)
    : ICommandHandler<ChangePasswordCommand, Result<Unit, OperationError>>
{
    /// <summary>Передаёт проверенные поля сервису без копирования данных сессии.</summary>
    /// <param name="request">Команда смены пароля.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение смены или безопасный отказ.</returns>
    /// <exception cref="ArgumentNullException">Команда не передана.</exception>
    public Task<Result<Unit, OperationError>> HandleAsync(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        // Личность и сессию сервис получает из доверенного контекста.
        ArgumentNullException.ThrowIfNull(request);
        return service.ChangeAsync(request.CurrentPassword, request.NewPassword, cancellationToken);
    }
}
