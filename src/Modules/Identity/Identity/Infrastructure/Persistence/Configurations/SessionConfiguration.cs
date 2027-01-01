using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает отображение серверной сессии на таблицу <c>identity.sessions</c>.
/// </summary>
public sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        // Таблица сессий принадлежит схеме identity и называется sessions.
        builder.ToTable(
            "sessions",
            "identity",
            table =>
            {
                // Срок жизни должен быть положительным: момент истечения строго позже создания.
                table.HasCheckConstraint(
                    "ck_sessions_expires_after_created",
                    "expires_at_utc > created_at_utc");

                // Отзыв не может произойти раньше создания сессии.
                table.HasCheckConstraint(
                    "ck_sessions_revoked_after_created",
                    "revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc");
            });

        // Первичный ключ — UUID сессии; связь с пользователем удаляет его сессии каскадно.
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasColumnName("id");
        builder.Property(session => session.UserId).HasColumnName("user_id");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .HasConstraintName("fk_sessions_users_user_id")
            .OnDelete(DeleteBehavior.Cascade);

        // В БД хранится только SHA-256 хеш токена в виде 64 hex-символов.
        builder.Property(session => session.TokenHash)
            .HasColumnName("token_hash")
            .HasColumnType("character(64)")
            .HasMaxLength(Session.TokenHashLength)
            .IsFixedLength()
            .IsRequired();

        builder.HasIndex(session => session.TokenHash)
            .HasDatabaseName("ux_sessions_token_hash")
            .IsUnique();

        // Моменты времени хранятся с часовым поясом PostgreSQL.
        builder.Property(session => session.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(session => session.ExpiresAtUtc)
            .HasColumnName("expires_at_utc")
            .HasColumnType("timestamptz")
            .IsRequired();
        // Дополнительные поля допускают отсутствие данных при обновлении существующих баз.
        builder.Property(session => session.IpAddress)
            .HasColumnName("ip_address")
            .HasMaxLength(64);

        builder.Property(session => session.UserAgent)
            .HasColumnName("user_agent")
            .HasMaxLength(512);

        builder.Property(session => session.LastActivityAtUtc)
            .HasColumnName("last_activity_at_utc")
            .HasColumnType("timestamptz");
        builder.Property(session => session.RevokedByUserId).HasColumnName("revoked_by_user_id");

        builder.Property(session => session.RevocationReason)
            .HasColumnName("revocation_reason")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(session => session.RevokedAtUtc)
            .HasColumnName("revoked_at_utc")
            .HasColumnType("timestamptz");
    }
}
