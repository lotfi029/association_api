using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Suppliers.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KPWSystemSupplier : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsSystem",
            schema: "sup",
            table: "Suppliers",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // KPW (2026-12-02): the system supplier «الجمعية» (a Vendor), seeded once with a fixed id
        // (Suppliers.Contracts.SystemSuppliers.Association). A purchase order with no supplier names it.
        migrationBuilder.Sql("""
            INSERT INTO sup."Suppliers" ("Id", "NameAr", "SupplierType", "IsActive", "IsSystem", "CreatedAtUtc")
            VALUES ('019ad5c0-0000-7000-8000-00000000a551', 'الجمعية', 1, true, true, now())
            ON CONFLICT ("Id") DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // The seeded row stays (BR-007); only the flag column goes.
        migrationBuilder.DropColumn(
            name: "IsSystem",
            schema: "sup",
            table: "Suppliers");
}
