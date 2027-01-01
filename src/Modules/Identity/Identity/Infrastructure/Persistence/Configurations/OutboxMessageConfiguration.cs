using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает таблицу исходящих сообщений, принадлежащую модулю Identity.
/// </summary>
public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        // Каждому модулю принадлежит собственная таблица с ограничениями состояния.
        builder.ToTable(
            "outbox_messages",
            "identity",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_outbox_messages_attempt_count",
                    "attempt_count >= 0");

                table.HasCheckConstraint(
                    "ck_outbox_messages_terminal_state",
                    "processed_at_utc IS NULL OR failed_at_utc IS NULL");

                table.HasCheckConstraint(
                    "ck_outbox_messages_next_attempt",
                    "(processed_at_utc IS NULL AND failed_at_utc IS NULL AND next_attempt_at_utc IS NOT NULL) OR " +
                    "((processed_at_utc IS NOT NULL OR failed_at_utc IS NOT NULL) AND next_attempt_at_utc IS NULL)");
            });

        // Идентификатор исходного события является первичным ключом; база не генерирует его заново.
        builder.HasKey(message => message.Id);

        builder.Property(message => message.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(message => message.EventType)
            .HasColumnName("event_type")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(message => message.Payload)
            .HasColumnName("payload")
            .HasColumnType("jsonb")
            .IsRequired();

        // Моменты времени и состояние повторов сохраняются вместе.
        builder.Property(message => message.OccurredAtUtc)
            .HasColumnName("occurred_at_utc")
            .HasColumnType("timestamptz");

        builder.Property(message => message.ProcessedAtUtc)
            .HasColumnName("processed_at_utc")
            .HasColumnType("timestamptz");

        builder.Property(message => message.FailedAtUtc)
            .HasColumnName("failed_at_utc")
            .HasColumnType("timestamptz");
        builder.Property(message => message.AttemptCount).HasColumnName("attempt_count");

        builder.Property(message => message.NextAttemptAtUtc)
            .HasColumnName("next_attempt_at_utc")
            .HasColumnType("timestamptz");

        builder.Property(message => message.LastErrorCode)
            .HasColumnName("last_error_code")
            .HasMaxLength(200);

        // Частичный индекс содержит только сообщения, которые могут быть обработаны воркером.
        builder.HasIndex(message => new
        {
            message.NextAttemptAtUtc,
            message.OccurredAtUtc,
            message.Id
        })
            .HasDatabaseName("ix_outbox_messages_pending")
            .HasFilter("processed_at_utc IS NULL AND failed_at_utc IS NULL");
    }
}
