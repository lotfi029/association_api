using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class DSDistributionSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Source",
            schema: "inv",
            table: "Distributions",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<Guid>(
            name: "SourceSupplierId",
            schema: "inv",
            table: "Distributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Distributions_SourceSupplierId",
            schema: "inv",
            table: "Distributions",
            column: "SourceSupplierId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Distributions_SourceSupplierId",
            schema: "inv",
            table: "Distributions");

        migrationBuilder.DropColumn(
            name: "Source",
            schema: "inv",
            table: "Distributions");

        migrationBuilder.DropColumn(
            name: "SourceSupplierId",
            schema: "inv",
            table: "Distributions");
    }
}
