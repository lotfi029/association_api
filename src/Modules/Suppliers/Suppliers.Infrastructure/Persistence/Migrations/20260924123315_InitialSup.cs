using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Suppliers.Infrastructure.Persistence.Migrations;

/// <summary>
/// split-sup-ben Phase 3, plan §4 (C3 migration layout). <b>Hand-edited</b>: generated
/// normally so the model snapshot is correct, then <see cref="Up"/>'s body replaced wholesale
/// - the tables already exist in <c>inv</c> (created by N1/N3), so this moves them
/// (<c>ALTER TABLE ... SET SCHEMA</c>, never drops and recreates - ids, rows, indexes and
/// <c>xmin</c> all survive intact) rather than the scaffolded <c>CreateTable</c>/
/// <c>CreateIndex</c> calls, which would fail outright against a database where both tables
/// already exist.
/// </summary>
public partial class InitialSup : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "sup");

        migrationBuilder.Sql("ALTER TABLE inv.\"Suppliers\" SET SCHEMA sup;");
        migrationBuilder.Sql("ALTER TABLE inv.\"SupplierProducts\" SET SCHEMA sup;");

        // D-SPL-6: no foreign key between schemas. This constraint pointed at inv."Products"
        // before the move; left in place, SET SCHEMA alone would make it a cross-schema FK,
        // which this split deliberately does not keep - ProductId's existence is checked at
        // write time via IProductDirectory instead (LinkSupplierProductHandler).
        // INV3 P7: IF EXISTS - on a fresh database INV3_P2_Masters (Inventory, earlier in SchemaOrder) already dropped it.
        migrationBuilder.Sql("ALTER TABLE sup.\"SupplierProducts\" DROP CONSTRAINT IF EXISTS \"FK_SupplierProducts_Products_ProductId\";");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Re-add the FK BEFORE moving the tables back - plan §4's own ordering rule (a table
        // moving into inv with a dangling reference to a not-yet-visible Products row would be
        // momentarily invalid otherwise, though in practice Postgres only checks the
        // constraint once both operations are in the same or sequential transactions; kept in
        // this order regardless, to match the documented convention exactly).
        migrationBuilder.Sql(
            "ALTER TABLE sup.\"SupplierProducts\" ADD CONSTRAINT \"FK_SupplierProducts_Products_ProductId\" "
            + "FOREIGN KEY (\"ProductId\") REFERENCES inv.\"Products\" (\"Id\") ON DELETE RESTRICT;");

        migrationBuilder.Sql("ALTER TABLE sup.\"SupplierProducts\" SET SCHEMA inv;");
        migrationBuilder.Sql("ALTER TABLE sup.\"Suppliers\" SET SCHEMA inv;");
    }
}
