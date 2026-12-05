using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>KL-A6: warehouse keepers are removed from the app. <c>inv."WarehouseKeepers"</c> is only unmapped - the
/// table and its rows stay (BR-007), so both bodies are empty.</summary>
public partial class KLA6UnmapWarehouseKeepers : Migration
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
