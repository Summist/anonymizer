using Anonymizer.Notifications.Domain.Emails;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Notifications.Infrastructure.Persistence.Configurations;

/// <summary>
/// Описывает содержимое письма и состояние его доставки.
/// </summary>
internal sealed class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    /// <summary>
    /// Настраивает ограничения состояния и поиск ожидающих писем.
    /// </summary>
    /// <param name="builder">Построитель таблицы писем.</param>
    public void Configure(EntityTypeBuilder<EmailMessage> builder)
    {
        // Срок повтора и завершение исключают друг друга.
        builder.ToTable(
            "email_messages",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_email_messages_attempt_count",
                    "attempt_count >= 0");
                table.HasCheckConstraint(
                    "ck_email_messages_lease",
                    "(lease_id IS NULL AND lease_expires_at_utc IS NULL) OR " +
                    "(status = 'Pending' AND lease_id IS NOT NULL AND lease_expires_at_utc IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_email_messages_status",
                    "(status = 'Pending' AND next_attempt_at_utc IS NOT NULL AND completed_at_utc IS NULL) OR " +
                    "(status IN ('Sent', 'Failed') AND next_attempt_at_utc IS NULL AND completed_at_utc IS NOT NULL)");
            });

        // Идентификатор назначает домен. Обе версии содержимого сохраняются без преобразования.
        builder.HasKey(mail => mail.Id);

        builder.Property(mail => mail.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(mail => mail.ActionUserId)
            .HasColumnName("action_user_id");

        builder.Property(mail => mail.Recipient)
            .HasColumnName("recipient")
            .HasMaxLength(EmailMessage.MaxRecipientLength)
            .IsRequired();

        builder.Property(mail => mail.Subject)
            .HasColumnName("subject")
            .HasMaxLength(EmailMessage.MaxSubjectLength)
            .IsRequired();

        builder.Property(mail => mail.TextBody)
            .HasColumnName("text_body")
            .HasMaxLength(EmailMessage.MaxTextBodyLength)
            .IsRequired();

        builder.Property(mail => mail.HtmlBody)
            .HasColumnName("html_body")
            .HasMaxLength(EmailMessage.MaxHtmlBodyLength);

        builder.Property(mail => mail.CreatedAtUtc)
            .HasColumnName("created_at_utc");

        builder.Property(mail => mail.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16);

        builder.Property(mail => mail.AttemptCount)
            .HasColumnName("attempt_count");

        builder.Property(mail => mail.NextAttemptAtUtc)
            .HasColumnName("next_attempt_at_utc");

        builder.Property(mail => mail.CompletedAtUtc)
            .HasColumnName("completed_at_utc");

        builder.Property(mail => mail.LeaseId)
            .HasColumnName("lease_id");

        builder.Property(mail => mail.LeaseExpiresAtUtc)
            .HasColumnName("lease_expires_at_utc");

        // Завершённые письма не участвуют в поиске следующей попытки.
        builder.HasIndex(mail => new { mail.NextAttemptAtUtc, mail.Id })
            .HasDatabaseName("ix_email_messages_pending")
            .HasFilter("status = 'Pending'");

        // Очистка выбирает самые старые письма отдельно для каждого конечного состояния.
        builder.HasIndex(mail => new { mail.Status, mail.CompletedAtUtc, mail.Id })
            .HasDatabaseName("ix_email_messages_completed")
            .HasFilter("status IN ('Sent', 'Failed')");
    }
}
