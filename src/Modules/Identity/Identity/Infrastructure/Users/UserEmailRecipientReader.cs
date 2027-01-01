using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Users;

/// <summary>
/// Читает подтверждённую почту в контексте владельца учётных записей.
/// </summary>
internal sealed class UserEmailRecipientReader : IUserEmailRecipientReader
{
    /// <summary>
    /// Фабрика независимых контекстов чтения.
    /// </summary>
    private readonly IDbContextFactory<IdentityDbContext> _factory;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="factory">Фабрика независимых контекстов чтения.</param>
    public UserEmailRecipientReader(IDbContextFactory<IdentityDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        _factory = factory;
    }

    /// <summary>
    /// Получает имя и текущий подтверждённый адрес для одного уведомления.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Получатель либо отсутствие доступного адреса.</returns>
    /// <exception cref="OperationCanceledException">Чтение отменено.</exception>
    public async Task<EmailRecipient?> GetAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Не используем контекст издателя, который может удерживать транзакцию исходящей очереди.
        await using IdentityDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        // Загружаем только данные для письма без отслеживания пользователя.
        return await dbContext.Users
            .AsNoTracking()
            .Where(user => user.Id == userId && user.EmailConfirmed && !string.IsNullOrWhiteSpace(user.Email))
            .Select(user => new EmailRecipient(
                user.Email!,
                user.FirstName))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }
}
