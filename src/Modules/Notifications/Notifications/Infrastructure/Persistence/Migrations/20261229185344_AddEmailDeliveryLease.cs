using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261229185344_AddEmailDeliveryLease : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "lease_expires_at_utc",
            schema: "notifications",
            table: "email_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "lease_id",
            schema: "notifications",
            table: "email_messages",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_email_messages_lease",
            schema: "notifications",
            table: "email_messages",
            sql: "(lease_id IS NULL AND lease_expires_at_utc IS NULL) OR (status = 'Pending' AND lease_id IS NOT NULL AND lease_expires_at_utc IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_email_messages_lease",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "lease_expires_at_utc",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "lease_id",
            schema: "notifications",
            table: "email_messages");
    }
}
