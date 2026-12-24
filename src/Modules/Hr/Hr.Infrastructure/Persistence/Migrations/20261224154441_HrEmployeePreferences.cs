using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261224154441_HrEmployeePreferences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "employee_preferences",
            schema: "hr",
            columns: table => new
            {
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                MenuPins = table.Column<string[]>(type: "text[]", nullable: false),
                CreatePins = table.Column<string[]>(type: "text[]", nullable: false),
                ReportPins = table.Column<string[]>(type: "text[]", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_employee_preferences", x => x.EmployeeId);
                table.ForeignKey(
                    name: "FK_employee_preferences_AspNetUsers_EmployeeId",
                    column: x => x.EmployeeId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(
            name: "employee_preferences",
            schema: "hr");
}
