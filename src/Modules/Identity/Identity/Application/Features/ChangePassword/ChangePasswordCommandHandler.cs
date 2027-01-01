using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Identity.Application.Features.ChangePassword;

/// <summary>
/// Делегирует атомарную смену пароля после авторизации и валидации.
/// </summary>
internal sealed class ChangePasswordCommandHandler
    : ICommandHandler<ChangePasswordCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Порт атомарной смены пароля владельца сессии.
    /// </summary>
    private readonly IChangePasswordService _service;

    /// <summary>
    /// Создаёт обработчик команды смены пароля.
    /// </summary>
    /// <param name="service">Сервис смены пароля владельца сессии.</param>
    /// <exception cref="ArgumentNullException">Сервис не передан.</exception>
    public ChangePasswordCommandHandler(IChangePasswordService service)
    {
        ArgumentNullException.ThrowIfNull(service);

        _service = service;
    }

    /// <summary>
    /// Передаёт проверенные поля сервису без копирования данных сессии.
    /// </summary>
    /// <param name="request">Команда смены пароля.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Подтверждение смены или безопасный отказ.</returns>
    /// <exception cref="ArgumentNullException">Команда не передана.</exception>
    public Task<Result<Unit, OperationError>> HandleAsync(
        ChangePasswordCommand request,
        CancellationToken cancellationToken)
    {
        // Личность и сессию сервис получает из доверенного контекста.
        ArgumentNullException.ThrowIfNull(request);

        return _service.ChangeAsync(
            request.CurrentPassword,
            request.NewPassword,
            cancellationToken);
    }
}
