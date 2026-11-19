using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <summary>
/// HR-REDESIGN (2026-11): employee files (profile image and contracts) are removed from the model
/// (owner decision D2, D5 - initials replace the photo). Both bodies are empty on purpose: the
/// employee-files table, its rows, the files on disk and each employee's nullable
/// <c>ProfileImageFileId</c> all stay (BR-007) - nothing maps or reads them any more. This
/// migration exists only so the model snapshot drops them. Never "fix" it by adding the scaffolded
/// DropTable / DropColumn calls back.
/// </summary>
public partial class HrRemoveEmployeeFilesAndPolicy : Migration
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
