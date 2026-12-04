using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Suppliers.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PNKSupplierTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SupplierTypes",
            schema: "sup",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierTypes", x => x.Id);
                table.CheckConstraint("CK_SupplierTypes_SortOrder", "\"SortOrder\" >= 1");
            });

        migrationBuilder.CreateTable(
            name: "SupplierTypeRules",
            schema: "sup",
            columns: table => new
            {
                Feature = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                SupplierTypeId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierTypeRules", x => new { x.Feature, x.SupplierTypeId });
                table.ForeignKey(
                    name: "FK_SupplierTypeRules_SupplierTypes_SupplierTypeId",
                    column: x => x.SupplierTypeId,
                    principalSchema: "sup",
                    principalTable: "SupplierTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        // PNK D13: the five old enum values become rows (codes = the old names, so filters keep working), and the
        // rules say which types each feature allows. The old byte column stays, nullable and unmapped (BR-007).
        migrationBuilder.Sql("""
            INSERT INTO sup."SupplierTypes" ("Id", "Code", "NameAr", "SortOrder", "IsActive", "CreatedAtUtc") VALUES
            ('019ae000-0000-7000-8000-000000005701', 'Vendor',            'مورد',        1, true, now()),
            ('019ae000-0000-7000-8000-000000005702', 'DonorIndividual',   'متبرع فرد',   2, true, now()),
            ('019ae000-0000-7000-8000-000000005703', 'DonorOrganisation', 'متبرع مؤسسي', 3, true, now()),
            ('019ae000-0000-7000-8000-000000005704', 'Government',        'جهة حكومية',  4, true, now()),
            ('019ae000-0000-7000-8000-000000005705', 'Other',             'أخرى',        5, true, now());

            INSERT INTO sup."SupplierTypeRules" ("Feature", "SupplierTypeId")
            SELECT 'PurchaseOrderSupplier', '019ae000-0000-7000-8000-000000005701'::uuid
            UNION ALL SELECT f, t::uuid FROM unnest(ARRAY['LineSponsor', 'MealRecipient', 'Sponsorship']) f
            CROSS JOIN unnest(ARRAY['019ae000-0000-7000-8000-000000005702', '019ae000-0000-7000-8000-000000005703',
                                    '019ae000-0000-7000-8000-000000005704', '019ae000-0000-7000-8000-000000005705']) t;

            ALTER TABLE sup."SupplierTypes" ADD CONSTRAINT "UX_SortOrder_SupplierTypes" UNIQUE ("SortOrder") DEFERRABLE INITIALLY DEFERRED;
            CREATE SEQUENCE IF NOT EXISTS sup.st_code_seq;
            """);
        migrationBuilder.Sql("""
            DO $seq$ BEGIN PERFORM setval('sup.st_code_seq', 5); END $seq$;
            """);

        migrationBuilder.AddColumn<Guid>(
            name: "SupplierTypeId",
            schema: "sup",
            table: "Suppliers",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE sup."Suppliers" SET "SupplierTypeId" = CASE "SupplierType"
                WHEN 1 THEN '019ae000-0000-7000-8000-000000005701'::uuid
                WHEN 2 THEN '019ae000-0000-7000-8000-000000005702'::uuid
                WHEN 3 THEN '019ae000-0000-7000-8000-000000005703'::uuid
                WHEN 4 THEN '019ae000-0000-7000-8000-000000005704'::uuid
                ELSE '019ae000-0000-7000-8000-000000005705'::uuid END;
            """);

        migrationBuilder.AlterColumn<Guid>(
            name: "SupplierTypeId",
            schema: "sup",
            table: "Suppliers",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<byte>(
            name: "SupplierType",
            schema: "sup",
            table: "Suppliers",
            type: "smallint",
            nullable: true,
            oldClrType: typeof(byte),
            oldType: "smallint");

        migrationBuilder.CreateIndex(
            name: "IX_Suppliers_SupplierTypeId",
            schema: "sup",
            table: "Suppliers",
            column: "SupplierTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierTypeRules_SupplierTypeId",
            schema: "sup",
            table: "SupplierTypeRules",
            column: "SupplierTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierTypes_Code",
            schema: "sup",
            table: "SupplierTypes",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SupplierTypes_SortOrder",
            schema: "sup",
            table: "SupplierTypes",
            column: "SortOrder");

        migrationBuilder.AddForeignKey(
            name: "FK_Suppliers_SupplierTypes_SupplierTypeId",
            schema: "sup",
            table: "Suppliers",
            column: "SupplierTypeId",
            principalSchema: "sup",
            principalTable: "SupplierTypes",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    // PNK D13: one-way for data. A type added after this migration has no old byte value, so going back would lose it.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("PNKSupplierTypes cannot be reverted; restore the pre-production-rework dump.");
}
