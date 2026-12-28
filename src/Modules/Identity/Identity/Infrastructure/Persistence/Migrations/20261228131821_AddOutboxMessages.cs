using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261228131821_AddOutboxMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                event_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                processed_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                failed_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                next_attempt_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                last_error_code = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox_messages", x => x.id);
                table.CheckConstraint("ck_outbox_messages_attempt_count", "attempt_count >= 0");
                table.CheckConstraint("ck_outbox_messages_next_attempt", "(processed_at_utc IS NULL AND failed_at_utc IS NULL AND next_attempt_at_utc IS NOT NULL) OR ((processed_at_utc IS NOT NULL OR failed_at_utc IS NOT NULL) AND next_attempt_at_utc IS NULL)");
                table.CheckConstraint("ck_outbox_messages_terminal_state", "processed_at_utc IS NULL OR failed_at_utc IS NULL");
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_pending",
            schema: "identity",
            table: "outbox_messages",
            columns: new[] { "next_attempt_at_utc", "occurred_at_utc", "id" },
            filter: "processed_at_utc IS NULL AND failed_at_utc IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "outbox_messages",
            schema: "identity");
    }
}
