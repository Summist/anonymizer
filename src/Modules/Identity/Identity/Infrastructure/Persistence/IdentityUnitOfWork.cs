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
    private readonly IdentityDbContext _context;

    /// <summary>
    /// Создаёт единицу работы в области текущего запроса.
    /// </summary>
    /// <param name="context">Контекст репозиториев модуля.</param>
    public IdentityUnitOfWork(IdentityDbContext context)
    {
        // Подготовленные изменения принадлежат одному контексту запроса.
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Никакой дополнительной бизнес-логики: сохраняем то, что подготовлено в контексте.
        return _context.SaveChangesAsync(cancellationToken);
    }
}
