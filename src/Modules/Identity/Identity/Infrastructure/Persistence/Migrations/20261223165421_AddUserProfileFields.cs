using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261223165421_AddUserProfileFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "first_name",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "last_name",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "patronymic",
            schema: "identity",
            table: "users",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "first_name",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "last_name",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "patronymic",
            schema: "identity",
            table: "users");
    }
}
