using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261227103514_FundSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AllowNegative",
            schema: "fin",
            table: "Funds",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "ParentFundId",
            schema: "fin",
            table: "Funds",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "ServesModule",
            schema: "fin",
            table: "Funds",
            type: "smallint",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Funds_ParentFundId",
            schema: "fin",
            table: "Funds",
            column: "ParentFundId");

        migrationBuilder.CreateIndex(
            name: "UX_Funds_ServesModule",
            schema: "fin",
            table: "Funds",
            column: "ServesModule",
            unique: true,
            filter: "\"ServesModule\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Funds_Parent",
            schema: "fin",
            table: "Funds",
            sql: "\"ParentFundId\" <> \"Id\"");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Funds_ServesModule",
            schema: "fin",
            table: "Funds",
            sql: "\"ServesModule\" BETWEEN 1 AND 5");

        migrationBuilder.AddForeignKey(
            name: "FK_Funds_Funds_ParentFundId",
            schema: "fin",
            table: "Funds",
            column: "ParentFundId",
            principalSchema: "fin",
            principalTable: "Funds",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // The two system funds that already serve a module (FundKind Kitchen = 2, Loan = 4 -> FundModule Kitchen = 2, Loans = 5).
        migrationBuilder.Sql("""
            UPDATE fin."Funds" SET "ServesModule" = CASE "Kind" WHEN 2 THEN 2 ELSE 5 END WHERE "Kind" IN (2, 4);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Funds_Funds_ParentFundId",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropIndex(
            name: "IX_Funds_ParentFundId",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropIndex(
            name: "UX_Funds_ServesModule",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Funds_Parent",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Funds_ServesModule",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropColumn(
            name: "AllowNegative",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropColumn(
            name: "ParentFundId",
            schema: "fin",
            table: "Funds");

        migrationBuilder.DropColumn(
            name: "ServesModule",
            schema: "fin",
            table: "Funds");
    }
}
