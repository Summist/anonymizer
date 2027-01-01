using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает отображение пользователя на таблицу <c>identity.users</c>.
/// </summary>
public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <summary>
    /// Ширина колонок username, сохранённая с начальной миграции.
    /// </summary>
    private const int UsernameColumnMaxLength = 320;

    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<User> builder)
    {
        // Таблица пользователей принадлежит схеме identity и называется users.
        builder.ToTable(
            "users",
            "identity");

        // Первичный ключ — UUID пользователя.
        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).HasColumnName("id");

        // Email и username хранятся в исходном и нормализованном виде; длина согласована с доменом.
        builder.Property(user => user.Email)
            .HasColumnName("email")
            .HasMaxLength(EmailRules.MaxLength);

        builder.Property(user => user.NormalizedEmail)
            .HasColumnName("normalized_email")
            .HasMaxLength(EmailRules.MaxLength);
        // Ширина колонок username сохранена 320 из начальной миграции, чтобы не сужать их и не терять данные;
        // фактическую длину username 3–50 проверяют домен и валидатор Application.
        builder.Property(user => user.UserName)
            .HasColumnName("user_name")
            .HasMaxLength(UsernameColumnMaxLength);

        builder.Property(user => user.NormalizedUserName)
            .HasColumnName("normalized_user_name")
            .HasMaxLength(UsernameColumnMaxLength);

        // Служебные поля Identity сохраняют стандартные имена в snake_case.
        builder.Property(user => user.PasswordHash).HasColumnName("password_hash");
        builder.Property(user => user.SecurityStamp).HasColumnName("security_stamp");

        builder.Property(user => user.ConcurrencyStamp)
            .HasColumnName("concurrency_stamp")
            .IsConcurrencyToken();
        builder.Property(user => user.EmailConfirmed).HasColumnName("email_confirmed");
        builder.Property(user => user.PhoneNumber).HasColumnName("phone_number");
        builder.Property(user => user.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
        builder.Property(user => user.TwoFactorEnabled).HasColumnName("two_factor_enabled");
        builder.Property(user => user.LockoutEnd).HasColumnName("lockout_end");
        builder.Property(user => user.LockoutEnabled).HasColumnName("lockout_enabled");
        builder.Property(user => user.AccessFailedCount).HasColumnName("access_failed_count");

        // Доменные поля активности и момента создания хранятся в отдельных колонках.
        builder.Property(user => user.IsActive).HasColumnName("is_active");

        builder.Property(user => user.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .HasColumnType("timestamptz");

        // Имя и фамилия обязательны; отчество необязательно и хранится в nullable-колонке.
        builder.Property(user => user.FirstName)
            .HasColumnName("first_name")
            .HasMaxLength(PersonNameRules.MaxLength)
            .IsRequired();

        builder.Property(user => user.LastName)
            .HasColumnName("last_name")
            .HasMaxLength(PersonNameRules.MaxLength)
            .IsRequired();

        builder.Property(user => user.Patronymic)
            .HasColumnName("patronymic")
            .HasMaxLength(PersonNameRules.MaxLength);

        // Уникальные индексы нормализованных email и username гарантируют уникальность логина и имени входа.
        builder.HasIndex(user => user.NormalizedEmail)
            .HasDatabaseName("ux_users_normalized_email")
            .IsUnique();

        builder.HasIndex(user => user.NormalizedUserName)
            .HasDatabaseName("ux_users_normalized_user_name")
            .IsUnique();
    }
}
