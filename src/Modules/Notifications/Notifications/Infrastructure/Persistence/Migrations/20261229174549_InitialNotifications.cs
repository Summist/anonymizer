using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261229174549_InitialNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "notifications");

        migrationBuilder.CreateTable(
            name: "email_messages",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                subject = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                text_body = table.Column<string>(type: "character varying(65536)", maxLength: 65536, nullable: false),
                html_body = table.Column<string>(type: "character varying(131072)", maxLength: 131072, nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                next_attempt_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_email_messages", x => x.id);
                table.CheckConstraint("ck_email_messages_attempt_count", "attempt_count >= 0");
                table.CheckConstraint("ck_email_messages_status", "(status = 'Pending' AND next_attempt_at_utc IS NOT NULL AND completed_at_utc IS NULL) OR (status IN ('Sent', 'Failed') AND next_attempt_at_utc IS NULL AND completed_at_utc IS NOT NULL)");
            });

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: "notifications",
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                consumer_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "C"),
                processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_messages", x => new { x.event_id, x.consumer_id });
            });

        migrationBuilder.CreateIndex(
            name: "ix_email_messages_pending",
            schema: "notifications",
            table: "email_messages",
            columns: new[] { "next_attempt_at_utc", "id" },
            filter: "status = 'Pending'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "email_messages",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "inbox_messages",
            schema: "notifications");
    }
}
