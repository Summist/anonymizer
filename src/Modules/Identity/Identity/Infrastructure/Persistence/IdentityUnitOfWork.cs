using Anonymizer.Identity.Application.Abstractions.Persistence;

namespace Anonymizer.Identity.Infrastructure.Persistence;

/// <summary>
/// Фиксирует изменения, подготовленные репозиториями модуля в общем контексте Identity.
/// </summary>
/// <remarks>
/// Реализация намеренно остаётся тонкой обёрткой над <c>IdentityDbContext.SaveChangesAsync</c>.<br/>
/// Транзакции, блокировки и проверка <c>SecurityStamp</c> принадлежат инфраструктурным сценариям<br/>
/// (<c>SessionIssuer</c>, регистрация, первичная настройка), а не единице работы.
/// </remarks>
internal sealed class IdentityUnitOfWork : IIdentityUnitOfWork
{
    /// <summary>
    /// Контекст EF Core с накопленными изменениями для сохранения.
    /// </summary>
    private readonly IdentityDbContext _dbContext;

    /// <summary>
    /// Создаёт единицу работы в области текущего запроса.
    /// </summary>
    /// <param name="dbContext">Контекст репозиториев модуля.</param>
    public IdentityUnitOfWork(IdentityDbContext dbContext)
    {
        // Подготовленные изменения принадлежат одному контексту запроса.
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Никакой дополнительной бизнес-логики: сохраняем то, что подготовлено в контексте.
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
