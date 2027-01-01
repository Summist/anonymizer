using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Запрашивает подтверждение электронной почты и применяет одноразовую ссылку.
/// </summary>
internal sealed class EmailConfirmationService : IEmailConfirmationService
{
    /// <summary>
    /// Общая механика выпуска и защищённого погашения ссылок в транзакциях.
    /// </summary>
    private readonly EmailActionService _emailActions;

    /// <summary>
    /// Создаёт сервис подтверждения почты.
    /// </summary>
    /// <param name="emailActions">Общая механика одноразовых ссылок.</param>
    public EmailConfirmationService(EmailActionService emailActions)
    {
        ArgumentNullException.ThrowIfNull(emailActions);

        _emailActions = emailActions;
    }

    /// <inheritdoc />
    public Task<Result<Unit, OperationError>> RequestConfirmationAsync(
        string email,
        CancellationToken cancellationToken)
    {
        return _emailActions.RequestAsync(
            email,
            EmailActionService.Confirmation,
            cancellationToken);
    }

    /// <summary>
    /// Создаёт первый запрос подтверждения в транзакции регистрации.
    /// </summary>
    /// <param name="dbContext">Контекст регистрации с назначенной ролью.</param>
    /// <param name="user">Новый пользователь.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Задача сохранения запроса.</returns>
    internal Task RequestConfirmationAsync(
        IdentityDbContext dbContext,
        User user,
        CancellationToken cancellationToken)
    {
        return _emailActions.SaveRequestAsync(
            dbContext,
            user,
            EmailActionService.Confirmation,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Unit, OperationError>> ConfirmEmailAsync(
        string token,
        CancellationToken cancellationToken)
    {
        return _emailActions.RedeemAsync(
            token,
            EmailActionService.Confirmation,
            ApplyConfirmationAsync,
            cancellationToken);
    }

    /// <summary>
    /// Подтверждает адрес владельца, уже отслеживаемого общей транзакцией.
    /// </summary>
    private static Task<Result<Unit, OperationError>> ApplyConfirmationAsync(
        IdentityDbContext dbContext,
        User user,
        CancellationToken cancellationToken)
    {
        user.ConfirmEmail();

        return Task.FromResult<Result<Unit, OperationError>>(new Unit());
    }
}
