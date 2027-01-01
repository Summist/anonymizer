using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101220100_InitialAnonymizationWorkflow : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "anonymization");

        migrationBuilder.CreateTable(
            name: "workflow_jobs",
            schema: "anonymization",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                stage = table.Column<int>(type: "integer", nullable: false),
                progress = table.Column<int>(type: "integer", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                protected_payload = table.Column<byte[]>(type: "bytea", nullable: false),
                error_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_jobs", x => x.id);
                table.CheckConstraint("ck_workflow_jobs_dates", "updated_at >= created_at");
                table.CheckConstraint("ck_workflow_jobs_error", "error_code ~ '^[a-z0-9._-]{1,80}$'");
                table.CheckConstraint("ck_workflow_jobs_lease", "(stage IN (2, 5, 8)) = (lease_until IS NOT NULL)");
                table.CheckConstraint("ck_workflow_jobs_owner", "owner_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("ck_workflow_jobs_payload", "octet_length(protected_payload) BETWEEN 1 AND 67109888");
                table.CheckConstraint("ck_workflow_jobs_progress", "progress BETWEEN 0 AND 100");
                table.CheckConstraint("ck_workflow_jobs_stage", "stage BETWEEN 1 AND 12");
                table.CheckConstraint("ck_workflow_jobs_version", "version >= 1");
            });

        migrationBuilder.CreateIndex(
            name: "ix_workflow_jobs_claim",
            schema: "anonymization",
            table: "workflow_jobs",
            columns: new[] { "updated_at", "id" },
            filter: "stage IN (1, 2, 4, 5, 7, 8)");

        migrationBuilder.CreateIndex(
            name: "ix_workflow_jobs_owner_updated",
            schema: "anonymization",
            table: "workflow_jobs",
            columns: new[] { "owner_id", "updated_at", "id" },
            descending: new[] { false, true, false });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "workflow_jobs",
            schema: "anonymization");
    }
}
