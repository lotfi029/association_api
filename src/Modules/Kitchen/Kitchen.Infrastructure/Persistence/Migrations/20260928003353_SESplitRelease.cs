using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SESplitRelease : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.AddColumn<byte>(
            name: "Purpose",
            schema: "kit",
            table: "MaterialRequests",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddColumn<Guid>(
            name: "SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ProductionOrderRequests",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                MaterialRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrderRequests", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionOrderRequests_MaterialRequests_MaterialRequestId",
                    column: x => x.MaterialRequestId,
                    principalSchema: "kit",
                    principalTable: "MaterialRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionOrderRequests_ProductionOrders_ProductionOrderId",
                    column: x => x.ProductionOrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionOrderStatusHistory",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                FromStatus = table.Column<byte>(type: "smallint", nullable: true),
                ToStatus = table.Column<byte>(type: "smallint", nullable: false),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrderStatusHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionOrderStatusHistory_ProductionOrders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests",
            columns: new[] { "SourcePlanId", "Purpose", "SourcePurchaseOrderId" },
            unique: true,
            filter: "\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3)")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            column: "SourcePurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrderRequests",
            column: "MaterialRequestId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderRequests_ProductionOrderId_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrderRequests",
            columns: new[] { "ProductionOrderId", "MaterialRequestId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderStatusHistory_OrderId_AtUtc",
            schema: "kit",
            table: "ProductionOrderStatusHistory",
            columns: new[] { "OrderId", "AtUtc" });

        // F1: a plan's existing requests were its (Initial) shortage requests; everything else stays Manual.
        migrationBuilder.Sql(@"UPDATE kit.""MaterialRequests"" SET ""Purpose"" = 2 WHERE ""SourcePlanId"" IS NOT NULL;");

        // F2 / C5: move KW's single MaterialRequestId into the link table - one active link per non-null value -
        // and refuse to go on unless every value arrived (the column is dropped right after).
        migrationBuilder.Sql(@"
INSERT INTO kit.""ProductionOrderRequests"" (""Id"", ""ProductionOrderId"", ""MaterialRequestId"", ""IsActive"", ""CreatedAtUtc"", ""UpdatedAtUtc"")
SELECT gen_random_uuid(), o.""Id"", o.""MaterialRequestId"", true, COALESCE(o.""UpdatedAtUtc"", o.""CreatedAtUtc""), NULL
FROM kit.""ProductionOrders"" o
WHERE o.""MaterialRequestId"" IS NOT NULL;");
        migrationBuilder.Sql(@"
DO $$
DECLARE links bigint; src bigint;
BEGIN
  SELECT count(*) INTO links FROM kit.""ProductionOrderRequests"";
  SELECT count(*) INTO src FROM kit.""ProductionOrders"" WHERE ""MaterialRequestId"" IS NOT NULL;
  IF links <> src THEN
    RAISE EXCEPTION 'SE-A2 link copy mismatch: % link rows for % non-null MaterialRequestId values', links, src;
  END IF;
END $$;");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionOrders_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropIndex(
            name: "IX_ProductionOrders_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");

        // F6: one synthetic history row per existing order, from its current state.
        migrationBuilder.Sql(@"
INSERT INTO kit.""ProductionOrderStatusHistory"" (""Id"", ""OrderId"", ""FromStatus"", ""ToStatus"", ""AtUtc"", ""EmployeeId"", ""Note"")
SELECT gen_random_uuid(), o.""Id"", NULL, o.""Status"", COALESCE(o.""UpdatedAtUtc"", o.""CreatedAtUtc""), NULL, 'migrated'
FROM kit.""ProductionOrders"" o;");

        // F6: insert-only, like the ledgers - a row trigger refuses UPDATE/DELETE and a statement trigger TRUNCATE.
        migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION kit.production_order_status_history_immutable() RETURNS trigger AS $$
BEGIN
  RAISE EXCEPTION 'kit.ProductionOrderStatusHistory is insert-only (SE-A2 F6)';
END;
$$ LANGUAGE plpgsql;");
        migrationBuilder.Sql(@"CREATE TRIGGER trg_production_order_status_history_immutable BEFORE UPDATE OR DELETE ON kit.""ProductionOrderStatusHistory"" FOR EACH ROW EXECUTE FUNCTION kit.production_order_status_history_immutable();");
        migrationBuilder.Sql(@"CREATE TRIGGER trg_production_order_status_history_no_truncate BEFORE TRUNCATE ON kit.""ProductionOrderStatusHistory"" FOR EACH STATEMENT EXECUTE FUNCTION kit.production_order_status_history_immutable();");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Restore KW's column from the links first (the latest active link per order), before the table goes.
        migrationBuilder.AddColumn<Guid>(
            name: "MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);
        migrationBuilder.Sql(@"
UPDATE kit.""ProductionOrders"" o SET ""MaterialRequestId"" = l.""MaterialRequestId""
FROM (SELECT DISTINCT ON (""ProductionOrderId"") ""ProductionOrderId"", ""MaterialRequestId""
      FROM kit.""ProductionOrderRequests"" WHERE ""IsActive"" ORDER BY ""ProductionOrderId"", ""CreatedAtUtc"" DESC) l
WHERE l.""ProductionOrderId"" = o.""Id"";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS kit.production_order_status_history_immutable() CASCADE;");

        migrationBuilder.DropTable(
            name: "ProductionOrderRequests",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderStatusHistory",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "Purpose",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            column: "MaterialRequestId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests",
            column: "SourcePlanId",
            unique: true,
            filter: "\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3)");

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionOrders_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            column: "MaterialRequestId",
            principalSchema: "kit",
            principalTable: "MaterialRequests",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
