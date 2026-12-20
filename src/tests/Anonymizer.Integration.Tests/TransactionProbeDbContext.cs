using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Минимальный контекст EF Core, отображающий сущность на тестовую таблицу.
/// </summary>
internal sealed class TransactionProbeDbContext : DbContext
{
    /// <summary>
    /// Создаёт контекст с переданными параметрами, включая общее соединение.
    /// </summary>
    /// <param name="options">Параметры контекста, собранные на соединении области транзакции.</param>
    public TransactionProbeDbContext(DbContextOptions<TransactionProbeDbContext> options)
        : base(options)
    {
        // Контекст не владеет соединением и транзакцией: ими управляет область транзакции.
    }

    /// <summary>
    /// Возвращает набор тестовых строк.
    /// </summary>
    internal DbSet<TransactionProbe> Probes
    {
        get
        {
            // Set возвращает набор, связанный с моделью этого контекста.
            return Set<TransactionProbe>();
        }
    }

    /// <summary>
    /// Настраивает отображение сущности на схему и таблицу тестовой базы.
    /// </summary>
    /// <param name="modelBuilder">Построитель модели EF Core.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Явно задаём схему и таблицу, чтобы EF Core и сырой SQL работали с одной таблицей.
        modelBuilder.Entity<TransactionProbe>(entity =>
        {
            // Идентификатор задаёт тест, поэтому база не должна генерировать его автоматически.
            entity.ToTable("transaction_probes", "anonymizer_integration");
            entity.HasKey(probe => probe.Id);
            entity.Property(probe => probe.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(probe => probe.Payload).HasColumnName("payload").IsRequired();
        });
    }
}
