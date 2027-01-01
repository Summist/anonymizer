using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Запрашивает восстановление доступа и меняет пароль по одноразовой ссылке.
/// </summary>
internal sealed class PasswordResetService : IPasswordResetService
{
    /// <summary>
    /// Общая механика выпуска и защищённого погашения ссылок в транзакциях.
    /// </summary>
    private readonly EmailActionService _emailActions;

    /// <summary>
    /// Вычисляет хеш нового пароля.
    /// </summary>
    private readonly IPasswordHasher<User> _hasher;

    /// <summary>
    /// Предоставляет время смены учётных данных.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Сериализует событие смены пароля для исходящей очереди.
    /// </summary>
    private readonly IIntegrationEventSerializer _serializer;

    /// <summary>
    /// Создаёт сервис восстановления пароля.
    /// </summary>
    /// <param name="emailActions">Общая механика одноразовых ссылок.</param>
    /// <param name="hasher">Хеширование нового пароля.</param>
    /// <param name="timeProvider">Источник времени.</param>
    /// <param name="serializer">Сериализатор исходящей очереди.</param>
    public PasswordResetService(
        EmailActionService emailActions,
        IPasswordHasher<User> hasher,
        TimeProvider timeProvider,
        IIntegrationEventSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(emailActions);
        ArgumentNullException.ThrowIfNull(hasher);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(serializer);

        _emailActions = emailActions;
        _hasher = hasher;
        _timeProvider = timeProvider;
        _serializer = serializer;
    }

    /// <inheritdoc />
    public Task<Result<Unit, OperationError>> RequestPasswordResetAsync(
        string email,
        CancellationToken cancellationToken)
    {
        return _emailActions.RequestAsync(
            email,
            EmailActionService.Reset,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Unit, OperationError>> ResetPasswordAsync(
        string token,
        string newPassword,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newPassword);

        return _emailActions.RedeemAsync(
            token,
            EmailActionService.Reset,
            (
                dbContext,
                user,
                ct) => ApplyResetAsync(
                dbContext,
                user,
                newPassword,
                ct),
            cancellationToken);
    }

    /// <summary>
    /// Меняет пароль и отзывает сессии владельца в общей транзакции.
    /// </summary>
    private Task<Result<Unit, OperationError>> ApplyResetAsync(
        IdentityDbContext dbContext,
        User user,
        string newPassword,
        CancellationToken cancellationToken)
    {
        string hash = _hasher.HashPassword(
            user,
            newPassword);

        return ChangePasswordService.ApplyAsync(
            dbContext,
            user,
            hash,
            null,
            _timeProvider.GetUtcNow(),
            _serializer,
            cancellationToken);
    }
}
