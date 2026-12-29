using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261229230235_AddEmailActions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "action_user_id",
            schema: "notifications",
            table: "email_messages",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "action_user_id",
            schema: "notifications",
            table: "email_messages");
    }
}
