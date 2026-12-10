using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KLF2StoreRetirementStatus : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "StoreRetirementAttemptAtUtc",
            schema: "kit",
            table: "ProductionSettings",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "StoreRetirementFailureArgs",
            schema: "kit",
            table: "ProductionSettings",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "StoreRetirementFailureCode",
            schema: "kit",
            table: "ProductionSettings",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "StoreRetirementFailureDescription",
            schema: "kit",
            table: "ProductionSettings",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "StoreRetirementAttemptAtUtc",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "StoreRetirementFailureArgs",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "StoreRetirementFailureCode",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "StoreRetirementFailureDescription",
            schema: "kit",
            table: "ProductionSettings");
    }
}
