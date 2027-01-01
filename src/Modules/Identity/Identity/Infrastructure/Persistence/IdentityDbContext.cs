using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Identity.Infrastructure.Persistence;

/// <summary>
/// Контекст EF Core для схемы <c>identity</c>: пользователи, роли, связи Identity, серверные сессии и исходящие сообщения.
/// </summary>
/// <remarks>
/// Наследует стандартную модель ASP.NET Core Identity и переопределяет имена таблиц и колонок<br/>
/// на snake_case в схеме <c>identity</c>. Контекст создаётся DI как scoped и используется<br/>
/// как <c>UserManager</c>, так и репозиториями/сервисами модуля.
/// </remarks>
public sealed class IdentityDbContext
    : Microsoft.AspNetCore.Identity.EntityFrameworkCore.IdentityDbContext<User, Role, Guid>
{
    /// <summary>
    /// Создаёт контекст с переданными параметрами подключения к PostgreSQL.
    /// </summary>
    /// <param name="options">Параметры EF Core, включая строку подключения и историю миграций.</param>
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options)
        : base(options)
    {
        // Конфигурация полностью задаётся через options и OnModelCreating.
    }

    /// <summary>
    /// Возвращает набор серверных сессий пользователей.
    /// </summary>
    public DbSet<Session> Sessions => Set<Session>();

    /// <summary>
    /// Возвращает исходящие интеграционные сообщения модуля Identity.
    /// </summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Сначала применяем стандартную модель Identity, затем переопределяем её имена и ограничения.
        base.OnModelCreating(builder);

        builder.HasDefaultSchema("identity");

        // Переименовываем стандартные таблицы Identity в snake_case в схеме identity.
        ConfigureStandardIdentityTables(builder);

        // Подключаем конфигурации пользователя, роли, сессии и исходящих сообщений.
        builder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
    }

    /// <summary>
    /// Настраивает имена таблиц и колонок стандартных сущностей Identity.
    /// </summary>
    /// <param name="builder">Построитель модели EF Core.</param>
    private static void ConfigureStandardIdentityTables(ModelBuilder builder)
    {
        // Связь пользователя и роли хранится в identity.user_roles с snake_case колонками.
        builder.Entity<IdentityUserRole<Guid>>(entity =>
        {
            entity.ToTable(
                "user_roles",
                "identity");
            entity.Property(link => link.UserId).HasColumnName("user_id");
            entity.Property(link => link.RoleId).HasColumnName("role_id");
        });

        // Утверждения пользователя хранятся в identity.user_claims.
        builder.Entity<IdentityUserClaim<Guid>>(entity =>
        {
            entity.ToTable(
                "user_claims",
                "identity");
            entity.Property(claim => claim.Id).HasColumnName("id");
            entity.Property(claim => claim.UserId).HasColumnName("user_id");
            entity.Property(claim => claim.ClaimType).HasColumnName("claim_type");
            entity.Property(claim => claim.ClaimValue).HasColumnName("claim_value");
        });

        // Утверждения роли хранятся в identity.role_claims.
        builder.Entity<IdentityRoleClaim<Guid>>(entity =>
        {
            entity.ToTable(
                "role_claims",
                "identity");
            entity.Property(claim => claim.Id).HasColumnName("id");
            entity.Property(claim => claim.RoleId).HasColumnName("role_id");
            entity.Property(claim => claim.ClaimType).HasColumnName("claim_type");
            entity.Property(claim => claim.ClaimValue).HasColumnName("claim_value");
        });

        // Внешние входы хранятся в identity.user_logins; в этом срезе таблица не используется.
        builder.Entity<IdentityUserLogin<Guid>>(entity =>
        {
            entity.ToTable(
                "user_logins",
                "identity");
            entity.Property(login => login.LoginProvider).HasColumnName("login_provider");
            entity.Property(login => login.ProviderKey).HasColumnName("provider_key");
            entity.Property(login => login.ProviderDisplayName).HasColumnName("provider_display_name");
            entity.Property(login => login.UserId).HasColumnName("user_id");
        });

        // Токены внешних провайдеров хранятся в identity.user_tokens; в этом срезе таблица не используется.
        builder.Entity<IdentityUserToken<Guid>>(entity =>
        {
            entity.ToTable(
                "user_tokens",
                "identity");
            entity.Property(token => token.UserId).HasColumnName("user_id");
            entity.Property(token => token.LoginProvider).HasColumnName("login_provider");
            entity.Property(token => token.Name).HasColumnName("name");
            entity.Property(token => token.Value).HasColumnName("value");
        });
    }
}
