using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KPWRequestsWithoutPlan : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SupplierId",
            schema: "kit",
            table: "ProductionRequests",
            type: "uuid",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "MealPlanId",
            schema: "kit",
            table: "ProductionLines",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // Forward-only: lines made without a meal plan have no MealPlanId (restore the pre-KPW dump to roll back).
        throw new NotSupportedException("KPWRequestsWithoutPlan is forward-only - restore the pre-KPW backup.");
}
