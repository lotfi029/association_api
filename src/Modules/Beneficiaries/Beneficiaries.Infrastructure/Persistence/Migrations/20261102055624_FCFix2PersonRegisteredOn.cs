using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FCFix2PersonRegisteredOn : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Notes",
            schema: "ben",
            table: "Families",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(500)",
            oldMaxLength: 500,
            oldNullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "RegisteredOn",
            schema: "ben",
            table: "Beneficiaries",
            type: "date",
            nullable: false,
            defaultValue: new DateOnly(1, 1, 1));

        // FC-FIX-2 (R-M2, schema v5 §1): every existing person takes the family's own registration date - the earliest
        // the person can have been registered; no row keeps the 0001-01-01 placeholder.
        migrationBuilder.Sql("""
        UPDATE ben."Beneficiaries" b SET "RegisteredOn" = f."RegisteredOn"
        FROM ben."Families" f WHERE f."Id" = b."FamilyId" AND b."RegisteredOn" = DATE '0001-01-01';
        """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RegisteredOn",
            schema: "ben",
            table: "Beneficiaries");

        migrationBuilder.AlterColumn<string>(
            name: "Notes",
            schema: "ben",
            table: "Families",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(1000)",
            oldMaxLength: 1000,
            oldNullable: true);
    }
}
