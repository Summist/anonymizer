using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261227220212_AddSessionManagement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ip_address",
            schema: "identity",
            table: "sessions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "last_activity_at_utc",
            schema: "identity",
            table: "sessions",
            type: "timestamptz",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "revocation_reason",
            schema: "identity",
            table: "sessions",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "revoked_by_user_id",
            schema: "identity",
            table: "sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "user_agent",
            schema: "identity",
            table: "sessions",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ip_address",
            schema: "identity",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "last_activity_at_utc",
            schema: "identity",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "revocation_reason",
            schema: "identity",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "revoked_by_user_id",
            schema: "identity",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "user_agent",
            schema: "identity",
            table: "sessions");
    }
}
