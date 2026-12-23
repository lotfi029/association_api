using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261222215917_NwfExpenseTypeCategory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ExpenseTypes_NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes",
            column: "NeedCategoryId");

        migrationBuilder.AddForeignKey(
            name: "FK_ExpenseTypes_NeedCategories_NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes",
            column: "NeedCategoryId",
            principalSchema: "ben",
            principalTable: "NeedCategories",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ExpenseTypes_NeedCategories_NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes");

        migrationBuilder.DropIndex(
            name: "IX_ExpenseTypes_NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes");

        migrationBuilder.DropColumn(
            name: "NeedCategoryId",
            schema: "ben",
            table: "ExpenseTypes");
    }
}
