using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;

namespace Anonymizer.Identity.Application.Features.RequestPasswordReset;

/// <summary>
/// Передаёт проверенные поля владельцу транзакции.
/// </summary>
internal sealed class RequestPasswordResetCommandHandler
    : ICommandHandler<RequestPasswordResetCommand, Result<Unit, OperationError>>
{
    /// <summary>
    /// Сервис выпуска и применения одноразовых ссылок, владеющий транзакцией операции.
    /// </summary>
    private readonly IPasswordResetService _service;

    /// <summary>
    /// Создаёт обработчик команды с сервисом одноразовых ссылок.
    /// </summary>
    /// <param name="service">Сервис одноразовых ссылок.</param>
    /// <exception cref="ArgumentNullException">Сервис не задан.</exception>
    public RequestPasswordResetCommandHandler(IPasswordResetService service)
    {
        ArgumentNullException.ThrowIfNull(service);

        _service = service;
    }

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
        return _service.RequestPasswordResetAsync(
            request.Email,
            cancellationToken);
    }
}
