using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FinanceR2b : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsOpeningBalance",
            schema: "fin",
            table: "Loans",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateOnly>(
            name: "OpeningAsOfDate",
            schema: "fin",
            table: "Loans",
            type: "date",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "TransactionId",
            schema: "fin",
            table: "LoanAllocations",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<bool>(
            name: "IsOpening",
            schema: "fin",
            table: "LoanAllocations",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Loans_OpeningAsOf",
            schema: "fin",
            table: "Loans",
            sql: "\"IsOpeningBalance\" = (\"OpeningAsOfDate\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoanAllocations_Opening",
            schema: "fin",
            table: "LoanAllocations",
            sql: "\"IsOpening\" = (\"TransactionId\" IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Loans_OpeningAsOf",
            schema: "fin",
            table: "Loans");

        migrationBuilder.DropCheckConstraint(
            name: "CK_LoanAllocations_Opening",
            schema: "fin",
            table: "LoanAllocations");

        migrationBuilder.DropColumn(
            name: "IsOpeningBalance",
            schema: "fin",
            table: "Loans");

        migrationBuilder.DropColumn(
            name: "OpeningAsOfDate",
            schema: "fin",
            table: "Loans");

        migrationBuilder.DropColumn(
            name: "IsOpening",
            schema: "fin",
            table: "LoanAllocations");

        migrationBuilder.AlterColumn<Guid>(
            name: "TransactionId",
            schema: "fin",
            table: "LoanAllocations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
