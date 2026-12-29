using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Users;

/// <summary>
/// Читает подтверждённую почту в контексте владельца учётных записей.
/// </summary>
/// <param name="factory">Фабрика независимых контекстов чтения.</param>
internal sealed class UserEmailRecipientReader(IDbContextFactory<IdentityDbContext> factory) : IUserEmailRecipientReader
{
    /// <summary>
    /// Получает имя и текущий подтверждённый адрес для одного уведомления.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Получатель либо отсутствие доступного адреса.</returns>
    /// <exception cref="OperationCanceledException">Чтение отменено.</exception>
    public async Task<EmailRecipient?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Не используем контекст издателя, который может удерживать транзакцию исходящей очереди.
        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Загружаем только данные для письма без отслеживания пользователя.
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == userId && user.EmailConfirmed && !string.IsNullOrWhiteSpace(user.Email))
            .Select(user => new EmailRecipient(user.Email!, user.FirstName))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }
}
