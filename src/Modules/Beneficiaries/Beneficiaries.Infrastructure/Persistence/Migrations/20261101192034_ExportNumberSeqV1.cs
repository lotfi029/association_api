using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class ExportNumberSeqV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // FC A4 (plan §3): the export numbers EXP-YYYY-NNNNNN (raw, like ben_number_seq - read through DocumentNumbering).
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS ben.export_number_seq START 1;");

        migrationBuilder.CreateTable(
            name: "FamilyExports",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ExportNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                Template = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Format = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Sections = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                IncludeHealth = table.Column<bool>(type: "boolean", nullable: false),
                ExportedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                ExportedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_FamilyExports", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_FamilyExports_FamilyId",
            schema: "ben",
            table: "FamilyExports",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyExports_Number",
            schema: "ben",
            table: "FamilyExports",
            column: "ExportNumber",
            unique: true);

        // FC-FIX-1: the export audit row (D-10) is insert-only, like every other audit ledger (99-grants.sql mirrors it).
        // Edited in place: ExportNumberSeqV1 had not been deployed (release 2 unreleased).
        migrationBuilder.Sql("""REVOKE UPDATE, DELETE ON ben."FamilyExports" FROM PUBLIC;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS ben.export_number_seq;");

        migrationBuilder.DropTable(
            name: "FamilyExports",
            schema: "ben");
    }
}
