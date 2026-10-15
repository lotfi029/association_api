using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KXExtras : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.AddColumn<decimal>(
            name: "ExtrasChargedCost",
            schema: "kit",
            table: "ProductionOrders",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "OverheadCost",
            schema: "kit",
            table: "ProductionOrders",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ChargeToOverhead",
            schema: "kit",
            table: "ProductionOrderLines",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "ExtraId",
            schema: "kit",
            table: "ProductionOrderLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsExtra",
            schema: "kit",
            table: "ProductionOrderLines",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "ChargeToOverhead",
            schema: "kit",
            table: "ProductionConsumption",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "SourceExtraId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ExtraId",
            schema: "kit",
            table: "MaterialRequestLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ProductionExtras",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                PlanId = table.Column<Guid>(type: "uuid", nullable: true),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ReasonCategory = table.Column<byte>(type: "smallint", nullable: false),
                ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Charge = table.Column<byte>(type: "smallint", nullable: false),
                FromKitchenQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                FromStoreQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ToPurchaseQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                EstimatedUnitValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                EstimatedValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ApprovalRequired = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                RequestedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DecidedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                MaterialRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                PurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                ProductionOrderLineId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceStatus = table.Column<byte>(type: "smallint", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionExtras", x => x.Id);
                table.CheckConstraint("CK_ProductionExtras_Charge", "\"Charge\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_ProductionExtras_Kind", "\"Kind\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_ProductionExtras_Quantity", "\"Quantity\" > 0");
                table.CheckConstraint("CK_ProductionExtras_ReasonCategory", "\"ReasonCategory\" BETWEEN 1 AND 5");
                table.CheckConstraint("CK_ProductionExtras_ReasonText", "char_length(btrim(\"ReasonText\")) BETWEEN 3 AND 500");
                table.CheckConstraint("CK_ProductionExtras_SourceStatus", "\"SourceStatus\" IS NULL OR \"SourceStatus\" BETWEEN 1 AND 3");
                table.CheckConstraint("CK_ProductionExtras_Split", "\"FromKitchenQty\" >= 0 AND \"FromStoreQty\" >= 0 AND \"ToPurchaseQty\" >= 0 AND \"FromKitchenQty\" + \"FromStoreQty\" + \"ToPurchaseQty\" = \"Quantity\"");
                table.CheckConstraint("CK_ProductionExtras_Status", "\"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_ProductionExtras_MaterialRequests_MaterialRequestId",
                    column: x => x.MaterialRequestId,
                    principalSchema: "kit",
                    principalTable: "MaterialRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionExtras_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionExtras_ProductionOrders_ProductionOrderId",
                    column: x => x.ProductionOrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionExtras_ProductionPlans_PlanId",
                    column: x => x.PlanId,
                    principalSchema: "kit",
                    principalTable: "ProductionPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionExtras_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionExtraStatusHistory",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ExtraId = table.Column<Guid>(type: "uuid", nullable: false),
                FromStatus = table.Column<byte>(type: "smallint", nullable: true),
                ToStatus = table.Column<byte>(type: "smallint", nullable: false),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionExtraStatusHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionExtraStatusHistory_ProductionExtras_ExtraId",
                    column: x => x.ExtraId,
                    principalSchema: "kit",
                    principalTable: "ProductionExtras",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderLines_ExtraId",
            schema: "kit",
            table: "ProductionOrderLines",
            column: "ExtraId",
            unique: true,
            filter: "\"ExtraId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests",
            columns: new[] { "SourcePlanId", "Purpose", "SourcePurchaseOrderId" },
            unique: true,
            filter: "\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3) AND \"Purpose\" <> 5")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "UX_MaterialRequests_SourceExtra_Live",
            schema: "kit",
            table: "MaterialRequests",
            columns: new[] { "SourceExtraId", "SourcePurchaseOrderId" },
            unique: true,
            filter: "\"SourceExtraId\" IS NOT NULL AND \"Status\" IN (1,2,3)")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequestLines_ExtraId",
            schema: "kit",
            table: "MaterialRequestLines",
            column: "ExtraId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_KitchenId",
            schema: "kit",
            table: "ProductionExtras",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_MaterialRequestId",
            schema: "kit",
            table: "ProductionExtras",
            column: "MaterialRequestId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_MealId_ProductId",
            schema: "kit",
            table: "ProductionExtras",
            columns: new[] { "MealId", "ProductId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_Number",
            schema: "kit",
            table: "ProductionExtras",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_PlanId",
            schema: "kit",
            table: "ProductionExtras",
            column: "PlanId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_ProductionOrderId",
            schema: "kit",
            table: "ProductionExtras",
            column: "ProductionOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_PurchaseOrderId",
            schema: "kit",
            table: "ProductionExtras",
            column: "PurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_SeasonId",
            schema: "kit",
            table: "ProductionExtras",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtras_Status",
            schema: "kit",
            table: "ProductionExtras",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionExtraStatusHistory_ExtraId_AtUtc",
            schema: "kit",
            table: "ProductionExtraStatusHistory",
            columns: new[] { "ExtraId", "AtUtc" });

        migrationBuilder.AddForeignKey(
            name: "FK_MaterialRequests_ProductionExtras_SourceExtraId",
            schema: "kit",
            table: "MaterialRequests",
            column: "SourceExtraId",
            principalSchema: "kit",
            principalTable: "ProductionExtras",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionOrderLines_ProductionExtras_ExtraId",
            schema: "kit",
            table: "ProductionOrderLines",
            column: "ExtraId",
            principalSchema: "kit",
            principalTable: "ProductionExtras",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // KX (plan §2.1): the KXR_ document number.
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS kit.kxr_number_seq START WITH 1 INCREMENT BY 1;");

        // KX (plan §2.3): insert-only, copied exactly from ProductionOrderStatusHistory (SESplitRelease) - the same
        // function shape, a row trigger and a no-truncate statement trigger, and (like it) no REVOKE (review C10).
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION kit.production_extra_status_history_immutable() RETURNS trigger AS $$
            BEGIN
              RAISE EXCEPTION 'kit.ProductionExtraStatusHistory is insert-only (KX)';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql("CREATE TRIGGER trg_production_extra_status_history_immutable BEFORE UPDATE OR DELETE ON kit.\"ProductionExtraStatusHistory\" FOR EACH ROW EXECUTE FUNCTION kit.production_extra_status_history_immutable();");
        migrationBuilder.Sql("CREATE TRIGGER trg_production_extra_status_history_no_truncate BEFORE TRUNCATE ON kit.\"ProductionExtraStatusHistory\" FOR EACH STATEMENT EXECUTE FUNCTION kit.production_extra_status_history_immutable();");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_production_extra_status_history_no_truncate ON kit.\"ProductionExtraStatusHistory\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_production_extra_status_history_immutable ON kit.\"ProductionExtraStatusHistory\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS kit.production_extra_status_history_immutable();");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kxr_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialRequests_ProductionExtras_SourceExtraId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionOrderLines_ProductionExtras_ExtraId",
            schema: "kit",
            table: "ProductionOrderLines");

        migrationBuilder.DropTable(
            name: "ProductionExtraStatusHistory",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionExtras",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_ProductionOrderLines_ExtraId",
            schema: "kit",
            table: "ProductionOrderLines");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "UX_MaterialRequests_SourceExtra_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequestLines_ExtraId",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropColumn(
            name: "ExtrasChargedCost",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "OverheadCost",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "ChargeToOverhead",
            schema: "kit",
            table: "ProductionOrderLines");

        migrationBuilder.DropColumn(
            name: "ExtraId",
            schema: "kit",
            table: "ProductionOrderLines");

        migrationBuilder.DropColumn(
            name: "IsExtra",
            schema: "kit",
            table: "ProductionOrderLines");

        migrationBuilder.DropColumn(
            name: "ChargeToOverhead",
            schema: "kit",
            table: "ProductionConsumption");

        migrationBuilder.DropColumn(
            name: "SourceExtraId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "ExtraId",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests",
            columns: new[] { "SourcePlanId", "Purpose", "SourcePurchaseOrderId" },
            unique: true,
            // KXF-3 (F2, a named exception to "never edit a shipped migration"): Down keeps "Purpose <> 5". Extra requests
            // (purpose 5) outlive this Down - a plan may hold several live ones - and the pre-KX strict filter would fail to
            // build on them. Up is byte-identical to the shipped KXExtras.
            filter: "\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3) AND \"Purpose\" <> 5")
            .Annotation("Npgsql:NullsDistinct", false);
    }
}
