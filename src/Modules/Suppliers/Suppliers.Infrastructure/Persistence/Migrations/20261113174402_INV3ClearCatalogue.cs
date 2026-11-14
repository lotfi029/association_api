using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Suppliers.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3ClearCatalogue : Migration
{
    /// <summary>
    /// INV3 P1 (plan §3): the supplier catalogue links every inventory product that P1 removed. SupplierProducts is a
    /// pure link table (supplier ↔ product, preferred flag, last known value), so its rows are cleared here, in
    /// Suppliers' own migration; suppliers themselves are untouched.
    /// </summary>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""DELETE FROM sup."SupplierProducts";""");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("INV3ClearCatalogue deleted the catalogue links; restore the pre-INV3 pg_dump instead (PROGRESS ## INV3-P1).");
}
