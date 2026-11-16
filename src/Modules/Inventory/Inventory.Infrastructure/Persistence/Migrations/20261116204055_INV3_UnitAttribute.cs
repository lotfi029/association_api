using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_UnitAttribute : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "UomId",
            schema: "inv",
            table: "ItemAttributeValues",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsUnit",
            schema: "inv",
            table: "ItemAttributes",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_ItemAttributeValues_UomId",
            schema: "inv",
            table: "ItemAttributeValues",
            column: "UomId");

        migrationBuilder.CreateIndex(
            name: "UX_ItemAttributeValues_AttributeId_UomId",
            schema: "inv",
            table: "ItemAttributeValues",
            columns: new[] { "AttributeId", "UomId" },
            unique: true,
            filter: "\"UomId\" IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "FK_ItemAttributeValues_UnitsOfMeasure_UomId",
            schema: "inv",
            table: "ItemAttributeValues",
            column: "UomId",
            principalSchema: "inv",
            principalTable: "UnitsOfMeasure",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ItemAttributeValues_UnitsOfMeasure_UomId",
            schema: "inv",
            table: "ItemAttributeValues");

        migrationBuilder.DropIndex(
            name: "IX_ItemAttributeValues_UomId",
            schema: "inv",
            table: "ItemAttributeValues");

        migrationBuilder.DropIndex(
            name: "UX_ItemAttributeValues_AttributeId_UomId",
            schema: "inv",
            table: "ItemAttributeValues");

        migrationBuilder.DropColumn(
            name: "UomId",
            schema: "inv",
            table: "ItemAttributeValues");

        migrationBuilder.DropColumn(
            name: "IsUnit",
            schema: "inv",
            table: "ItemAttributes");
    }
}
