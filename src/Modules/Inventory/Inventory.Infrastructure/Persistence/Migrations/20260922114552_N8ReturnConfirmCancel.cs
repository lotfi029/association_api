using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class N8ReturnConfirmCancel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "inv",
            table: "StockReturns",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CancelledByEmployeeId",
            schema: "inv",
            table: "StockReturns",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ConfirmedByEmployeeId",
            schema: "inv",
            table: "StockReturns",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CancelReason",
            schema: "inv",
            table: "StockReturns");

        migrationBuilder.DropColumn(
            name: "CancelledByEmployeeId",
            schema: "inv",
            table: "StockReturns");

        migrationBuilder.DropColumn(
            name: "ConfirmedByEmployeeId",
            schema: "inv",
            table: "StockReturns");
    }
}
