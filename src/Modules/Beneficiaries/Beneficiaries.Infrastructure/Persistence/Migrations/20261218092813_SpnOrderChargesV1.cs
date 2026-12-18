using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218092813_SpnOrderChargesV1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "ChargeChoice",
            schema: "spn",
            table: "Orders",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddColumn<string>(
            name: "ChargeReason",
            schema: "spn",
            table: "Orders",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "OrderCharges",
            schema: "spn",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                PayerKind = table.Column<byte>(type: "smallint", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                PartyAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                ForFamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                ForSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderCharges", x => x.Id);
                table.CheckConstraint("CK_OrderCharges_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_OrderCharges_Payer", "(\"PayerKind\" = 1 AND \"SupplierId\" IS NOT NULL) OR (\"PayerKind\" = 2 AND \"SupplierId\" IS NULL)");
                table.ForeignKey(
                    name: "FK_OrderCharges_OrderLines_OrderLineId",
                    column: x => x.OrderLineId,
                    principalSchema: "spn",
                    principalTable: "OrderLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OrderCharges_Orders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "spn",
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Orders_ChargeChoice",
            schema: "spn",
            table: "Orders",
            sql: "\"ChargeChoice\" IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_OrderCharges_OrderId",
            schema: "spn",
            table: "OrderCharges",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_OrderCharges_OrderLineId",
            schema: "spn",
            table: "OrderCharges",
            column: "OrderLineId");

        migrationBuilder.CreateIndex(
            name: "IX_OrderCharges_Pocket",
            schema: "spn",
            table: "OrderCharges",
            columns: new[] { "FundId", "PartyAccountId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrderCharges",
            schema: "spn");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Orders_ChargeChoice",
            schema: "spn",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "ChargeChoice",
            schema: "spn",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "ChargeReason",
            schema: "spn",
            table: "Orders");
    }
}
