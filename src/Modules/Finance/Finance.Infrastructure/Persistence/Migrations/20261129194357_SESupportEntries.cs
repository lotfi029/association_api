using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SESupportEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.CreateTable(
            name: "SupportEntries",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ProgramItemId = table.Column<Guid>(type: "uuid", nullable: true),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Frequency = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupportEntries", x => x.Id);
                table.CheckConstraint("CK_SupportEntries_Dates", "\"EndDate\" IS NULL OR (\"EndDate\" >= \"StartDate\" AND (\"Frequency\" <> 1 OR \"Status\" = 3))");
                table.CheckConstraint("CK_SupportEntries_Frequency", "\"Frequency\" BETWEEN 1 AND 5");
                table.CheckConstraint("CK_SupportEntries_Kind", "(\"Kind\" = 1 AND \"Amount\" > 0 AND \"ProgramItemId\" IS NULL AND \"Quantity\" IS NULL) OR (\"Kind\" = 2 AND \"Amount\" IS NULL AND \"ProgramItemId\" IS NOT NULL AND \"Quantity\" > 0)");
                table.CheckConstraint("CK_SupportEntries_Status", "\"Status\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_SupportEntries_ProgramEnrollments_EnrollmentId",
                    column: x => x.EnrollmentId,
                    principalSchema: "fin",
                    principalTable: "ProgramEnrollments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupportEntries_ProgramItems_ProgramItemId",
                    column: x => x.ProgramItemId,
                    principalSchema: "fin",
                    principalTable: "ProgramItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupportEntries_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 23");

        migrationBuilder.CreateIndex(
            name: "IX_SupportEntries_EnrollmentId",
            schema: "fin",
            table: "SupportEntries",
            column: "EnrollmentId");

        migrationBuilder.CreateIndex(
            name: "IX_SupportEntries_NeedLineId",
            schema: "fin",
            table: "SupportEntries",
            column: "NeedLineId",
            filter: "\"NeedLineId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_SupportEntries_ProgramId_Status",
            schema: "fin",
            table: "SupportEntries",
            columns: new[] { "ProgramId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_SupportEntries_ProgramItemId",
            schema: "fin",
            table: "SupportEntries",
            column: "ProgramItemId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SupportEntries",
            schema: "fin");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 18");
    }
}
