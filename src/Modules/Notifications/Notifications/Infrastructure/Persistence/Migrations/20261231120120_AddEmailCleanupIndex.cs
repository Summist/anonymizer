using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261231120120_AddEmailCleanupIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_email_messages_completed",
            schema: "notifications",
            table: "email_messages",
            columns: new[] { "status", "completed_at_utc", "id" },
            filter: "status IN ('Sent', 'Failed')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_email_messages_completed",
            schema: "notifications",
            table: "email_messages");
    }
}
