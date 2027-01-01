using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Roles;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает отображение роли на таблицу <c>identity.roles</c> и начальный набор ролей.
/// </summary>
public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    /// <summary>
    /// Стабильный идентификатор системной роли администратора.
    /// </summary>
    private static readonly Guid _adminRoleId = Guid.Parse("01900000-0000-7000-8000-000000000001");

    /// <summary>
    /// Стабильный идентификатор системной роли пользователя.
    /// </summary>
    private static readonly Guid _userRoleId = Guid.Parse("01900000-0000-7000-8000-000000000002");

    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        // Таблица ролей принадлежит схеме identity и называется roles.
        builder.ToTable(
            "roles",
            "identity");

        // Первичный ключ — UUID роли; имя и нормализованное имя ограничены разумной длиной.
        builder.HasKey(role => role.Id);
        builder.Property(role => role.Id).HasColumnName("id");

        builder.Property(role => role.Name)
            .HasColumnName("name")
            .HasMaxLength(256);

        builder.Property(role => role.NormalizedName)
            .HasColumnName("normalized_name")
            .HasMaxLength(256);

        builder.Property(role => role.ConcurrencyStamp)
            .HasColumnName("concurrency_stamp")
            .IsConcurrencyToken();

        // Уникальный индекс не даёт создать две роли с одинаковым нормализованным именем.
        builder.HasIndex(role => role.NormalizedName)
            .HasDatabaseName("ux_roles_normalized_name")
            .IsUnique();

        // Начальные роли Admin и User засеваются миграцией с фиксированными идентификаторами.
        builder.HasData(
            CreateSeedRole(
                UserRole.Admin,
                _adminRoleId,
                "seed-admin-concurrency-stamp"),
            CreateSeedRole(
                UserRole.User,
                _userRoleId,
                "seed-user-concurrency-stamp"));
    }

    /// <summary>
    /// Создаёт фиксированную seed-роль с заданными идентификатором и штампом конкурентности.
    /// </summary>
    /// <param name="role">Системная роль для seed-записи.</param>
    /// <param name="id">Фиксированный идентификатор, не зависящий от запуска миграции.</param>
    /// <param name="concurrencyStamp">Фиксированный штамп конкурентности для стабильной миграции.</param>
    /// <returns>Сущность роли для <c>HasData</c>.</returns>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Role.Create"/> вернул отказ: seed-роль не входит в фиксированный набор <see cref="UserRole"/>.
    /// </exception>
    private static Role CreateSeedRole(
        UserRole role,
        Guid id,
        string concurrencyStamp)
    {
        // Создаём роль через доменную фабрику, чтобы имя и нормализованное имя пришли из enum.
        Result<Role, OperationError> createResult = Role.Create(role);
        Role seedRole = createResult switch
        {
            // Seed-роли задаются константами UserRole: отказ фабрики означает ошибку кода, а не пользовательский ввод.
            Role created => created,
            OperationError error => throw new InvalidOperationException(
                $"Seed-роль должна входить в фиксированный набор системных ролей. Код ошибки: {error.Code}.")
        };

        // Переопределяем случайные значения фабрики фиксированными для детерминированной миграции.
        seedRole.Id = id;
        seedRole.ConcurrencyStamp = concurrencyStamp;

        return seedRole;
    }
}
