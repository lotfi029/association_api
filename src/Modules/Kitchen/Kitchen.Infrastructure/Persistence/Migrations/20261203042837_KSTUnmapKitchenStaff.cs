using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <summary>
/// KST (2026-12-03): kitchen staff removed from the app. The entity leaves the EF model, but <c>kit."KitchenStaff"</c>
/// and its rows stay in the database (BR-007) - both bodies are empty on purpose. The kitchen delete engine still
/// removes a deleted kitchen's old rows through raw SQL.
/// </summary>
public partial class KSTUnmapKitchenStaff : Migration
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
