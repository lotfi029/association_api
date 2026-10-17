using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// BS-A5 (changes #4, #6): a sponsorship's end date becomes optional (open-ended), with the stored generated column
/// <c>IsOpenEnded</c> and the date check widened; the overpayment policy is removed (the per-sponsor column and the global
/// <c>Finance.SponsorshipOverpaymentPolicy</c> setting row). Existing sponsorships keep their end dates; existing credit
/// allocations stay (history). <see cref="Down"/> refuses while any sponsorship is open-ended - it can't invent an end date.
/// </summary>
public partial class BSOpenEndedSponsorships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Sponsorships_Dates",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "OverpaymentPolicy",
            schema: "fin",
            table: "SponsorSettings");

        migrationBuilder.AlterColumn<DateOnly>(
            name: "EndDate",
            schema: "fin",
            table: "Sponsorships",
            type: "date",
            nullable: true,
            oldClrType: typeof(DateOnly),
            oldType: "date");

        migrationBuilder.AddColumn<bool>(
            name: "IsOpenEnded",
            schema: "fin",
            table: "Sponsorships",
            type: "boolean",
            nullable: false,
            computedColumnSql: "\"EndDate\" IS NULL",
            stored: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Sponsorships_Dates",
            schema: "fin",
            table: "Sponsorships",
            sql: "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");

        migrationBuilder.Sql("""DELETE FROM fin."Settings" WHERE "Key" = 'Finance.SponsorshipOverpaymentPolicy';""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM fin."Sponsorships" WHERE "EndDate" IS NULL) THEN
                    RAISE EXCEPTION 'BSOpenEndedSponsorships.Down: open-ended sponsorships exist - give them an end date (or restore the pre-BS dump) first';
                END IF;
            END $$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_Sponsorships_Dates",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "IsOpenEnded",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.AlterColumn<DateOnly>(
            name: "EndDate",
            schema: "fin",
            table: "Sponsorships",
            type: "date",
            nullable: false,
            defaultValue: new DateOnly(1, 1, 1),
            oldClrType: typeof(DateOnly),
            oldType: "date",
            oldNullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "OverpaymentPolicy",
            schema: "fin",
            table: "SponsorSettings",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Sponsorships_Dates",
            schema: "fin",
            table: "Sponsorships",
            sql: "\"EndDate\" >= \"StartDate\"");

        migrationBuilder.Sql("""
            INSERT INTO fin."Settings" ("Key", "Value", "Category", "Description")
            VALUES ('Finance.SponsorshipOverpaymentPolicy', 'Reject', 'Finance',
                    'O4: Reject or Credit - what happens to a payment above the remaining total (a sponsor can override it).')
            ON CONFLICT ("Key") DO NOTHING;
            """);
    }
}
