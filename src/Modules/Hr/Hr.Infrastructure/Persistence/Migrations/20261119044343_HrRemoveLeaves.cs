using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <summary>
/// HR-REDESIGN (2026-11): the leave feature is removed from the model (owner decision D2).
/// Both bodies are empty on purpose: <c>hr.leave_requests</c> and
/// <c>hr.employee_leave_entitlements</c> and their rows stay in the database (BR-007) - nothing
/// maps or reads them any more. This migration exists only so the model snapshot drops the two
/// entities. Never "fix" it by adding the scaffolded <c>DropTable</c> calls back.
/// </summary>
public partial class HrRemoveLeaves : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
