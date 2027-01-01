using Anonymizer.Infrastructure.Inbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Notifications.Infrastructure.Persistence.Configurations;

/// <summary>
/// Описывает квитанции в формате общего хранилища входящих событий.
/// </summary>
internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    /// <summary>
    /// Настраивает уникальный ключ события и получателя.
    /// </summary>
    /// <param name="builder">Построитель таблицы квитанций.</param>
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        // Сравнение идентификаторов получателя должно учитывать регистр.
        builder.ToTable("inbox_messages");

        builder.HasKey(receipt => new { receipt.EventId, receipt.ConsumerId });

        builder.Property(receipt => receipt.EventId)
            .HasColumnName("event_id")
            .ValueGeneratedNever();

        builder.Property(receipt => receipt.ConsumerId)
            .HasColumnName("consumer_id")
            .HasMaxLength(InboxMessage.MaxConsumerIdLength)
            .UseCollation("C")
            .IsRequired();

        builder.Property(receipt => receipt.ProcessedAtUtc)
            .HasColumnName("processed_at_utc");
    }
}
