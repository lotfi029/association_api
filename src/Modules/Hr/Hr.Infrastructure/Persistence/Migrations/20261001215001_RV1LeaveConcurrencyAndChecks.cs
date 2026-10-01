using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RV1LeaveConcurrencyAndChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // RV1 (HR-M1): the xmin row version is Postgres's system column - no DDL (FIX-2 / INV-FIX-5:
        // the scaffolded AddColumn is removed; the snapshot records the shadow property).
        migrationBuilder.AddCheckConstraint(
            name: "ck_leave_requests_kind",
            schema: "hr",
            table: "leave_requests",
            sql: "\"Kind\" IN (1, 2, 3)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_leave_requests_status",
            schema: "hr",
            table: "leave_requests",
            sql: "\"Status\" IN (1, 2, 3, 4)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_leave_requests_kind",
            schema: "hr",
            table: "leave_requests");

        migrationBuilder.DropCheckConstraint(
            name: "ck_leave_requests_status",
            schema: "hr",
            table: "leave_requests");
    }
}
