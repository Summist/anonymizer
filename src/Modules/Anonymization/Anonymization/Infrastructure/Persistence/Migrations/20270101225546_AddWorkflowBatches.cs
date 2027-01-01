using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101225546_AddWorkflowBatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "lease_id",
            schema: "anonymization",
            table: "workflow_jobs",
            type: "uuid",
            nullable: true);

        // Предыдущая версия не различала поколения аренды.
        // После миграции работающие задания безопасно захватываются заново.
        migrationBuilder.Sql(
            """
            UPDATE anonymization.workflow_jobs
            SET lease_id = gen_random_uuid(), lease_until = clock_timestamp()
            WHERE stage IN (2, 5, 8);
            """);

        migrationBuilder.AddColumn<long>(
            name: "marker_bytes",
            schema: "anonymization",
            table: "workflow_jobs",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<long>(
            name: "next_marker_id",
            schema: "anonymization",
            table: "workflow_jobs",
            type: "bigint",
            nullable: false,
            defaultValue: 1L);

        migrationBuilder.CreateTable(
            name: "workflow_batch_sets",
            schema: "anonymization",
            columns: table => new
            {
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                id = table.Column<Guid>(type: "uuid", nullable: false),
                is_published = table.Column<bool>(type: "boolean", nullable: false),
                stored_bytes = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_batch_sets", x => new { x.job_id, x.id });
                table.CheckConstraint("ck_workflow_batch_sets_bytes", "stored_bytes BETWEEN 0 AND 8589934592");
                table.ForeignKey(
                    name: "FK_workflow_batch_sets_workflow_jobs_job_id",
                    column: x => x.job_id,
                    principalSchema: "anonymization",
                    principalTable: "workflow_jobs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "workflow_markers",
            schema: "anonymization",
            columns: table => new
            {
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                id = table.Column<long>(type: "bigint", nullable: false),
                blind_index = table.Column<byte[]>(type: "bytea", nullable: false),
                protected_payload = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_markers", x => new { x.job_id, x.id });
                table.CheckConstraint("ck_workflow_markers_blind_index", "octet_length(blind_index) = 32");
                table.CheckConstraint("ck_workflow_markers_id", "id > 0");
                table.CheckConstraint("ck_workflow_markers_payload", "octet_length(protected_payload) BETWEEN 1 AND 4195328");
                table.ForeignKey(
                    name: "FK_workflow_markers_workflow_jobs_job_id",
                    column: x => x.job_id,
                    principalSchema: "anonymization",
                    principalTable: "workflow_jobs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "workflow_batches",
            schema: "anonymization",
            columns: table => new
            {
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_set_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                start_index = table.Column<long>(type: "bigint", nullable: false),
                item_count = table.Column<int>(type: "integer", nullable: false),
                protected_payload = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_batches", x => new { x.job_id, x.batch_set_id, x.kind, x.start_index });
                table.CheckConstraint("ck_workflow_batches_kind", "kind BETWEEN 1 AND 5");
                table.CheckConstraint("ck_workflow_batches_payload", "octet_length(protected_payload) BETWEEN 1 AND 4195328");
                table.CheckConstraint("ck_workflow_batches_range", "start_index >= 0 AND item_count BETWEEN 1 AND 65536 AND start_index <= 9223372036854775807 - item_count");
                table.ForeignKey(
                    name: "FK_workflow_batches_workflow_batch_sets_job_id_batch_set_id",
                    columns: x => new { x.job_id, x.batch_set_id },
                    principalSchema: "anonymization",
                    principalTable: "workflow_batch_sets",
                    principalColumns: new[] { "job_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "workflow_review_batches",
            schema: "anonymization",
            columns: table => new
            {
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_set_id = table.Column<Guid>(type: "uuid", nullable: false),
                start_index = table.Column<long>(type: "bigint", nullable: false),
                item_count = table.Column<int>(type: "integer", nullable: false),
                protected_payload = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_review_batches", x => new { x.job_id, x.batch_set_id, x.start_index });
                table.CheckConstraint("ck_workflow_review_batches_payload", "octet_length(protected_payload) BETWEEN 1 AND 4195328");
                table.CheckConstraint("ck_workflow_review_batches_range", "start_index >= 0 AND item_count BETWEEN 1 AND 65536 AND start_index <= 9223372036854775807 - item_count");
                table.ForeignKey(
                    name: "FK_workflow_review_batches_workflow_batch_sets_job_id_batch_se~",
                    columns: x => new { x.job_id, x.batch_set_id },
                    principalSchema: "anonymization",
                    principalTable: "workflow_batch_sets",
                    principalColumns: new[] { "job_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "workflow_marker_memberships",
            schema: "anonymization",
            columns: table => new
            {
                job_id = table.Column<Guid>(type: "uuid", nullable: false),
                batch_set_id = table.Column<Guid>(type: "uuid", nullable: false),
                marker_id = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workflow_marker_memberships", x => new { x.job_id, x.batch_set_id, x.marker_id });
                table.ForeignKey(
                    name: "FK_workflow_marker_memberships_workflow_batch_sets_job_id_batc~",
                    columns: x => new { x.job_id, x.batch_set_id },
                    principalSchema: "anonymization",
                    principalTable: "workflow_batch_sets",
                    principalColumns: new[] { "job_id", "id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_workflow_marker_memberships_workflow_markers_job_id_marker_~",
                    columns: x => new { x.job_id, x.marker_id },
                    principalSchema: "anonymization",
                    principalTable: "workflow_markers",
                    principalColumns: new[] { "job_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_workflow_jobs_lease_id",
            schema: "anonymization",
            table: "workflow_jobs",
            sql: "(stage IN (2, 5, 8)) = (lease_id IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_workflow_jobs_marker_bytes",
            schema: "anonymization",
            table: "workflow_jobs",
            sql: "marker_bytes BETWEEN 0 AND 8589934592");

        migrationBuilder.AddCheckConstraint(
            name: "ck_workflow_jobs_marker_id",
            schema: "anonymization",
            table: "workflow_jobs",
            sql: "next_marker_id >= 1");

        migrationBuilder.CreateIndex(
            name: "IX_workflow_marker_memberships_job_id_marker_id",
            schema: "anonymization",
            table: "workflow_marker_memberships",
            columns: new[] { "job_id", "marker_id" });

        migrationBuilder.CreateIndex(
            name: "ux_workflow_markers_blind_index",
            schema: "anonymization",
            table: "workflow_markers",
            columns: new[] { "job_id", "blind_index" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "workflow_batches",
            schema: "anonymization");

        migrationBuilder.DropTable(
            name: "workflow_marker_memberships",
            schema: "anonymization");

        migrationBuilder.DropTable(
            name: "workflow_review_batches",
            schema: "anonymization");

        migrationBuilder.DropTable(
            name: "workflow_markers",
            schema: "anonymization");

        migrationBuilder.DropTable(
            name: "workflow_batch_sets",
            schema: "anonymization");

        migrationBuilder.DropCheckConstraint(
            name: "ck_workflow_jobs_lease_id",
            schema: "anonymization",
            table: "workflow_jobs");

        migrationBuilder.DropCheckConstraint(
            name: "ck_workflow_jobs_marker_bytes",
            schema: "anonymization",
            table: "workflow_jobs");

        migrationBuilder.DropCheckConstraint(
            name: "ck_workflow_jobs_marker_id",
            schema: "anonymization",
            table: "workflow_jobs");

        migrationBuilder.DropColumn(
            name: "lease_id",
            schema: "anonymization",
            table: "workflow_jobs");

        migrationBuilder.DropColumn(
            name: "marker_bytes",
            schema: "anonymization",
            table: "workflow_jobs");

        migrationBuilder.DropColumn(
            name: "next_marker_id",
            schema: "anonymization",
            table: "workflow_jobs");
    }
}
