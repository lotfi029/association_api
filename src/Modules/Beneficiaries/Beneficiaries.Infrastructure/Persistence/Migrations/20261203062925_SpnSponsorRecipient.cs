using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SpnSponsorRecipient : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "OrderLines",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "OrderLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "Needs",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Needs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Events",
            type: "uuid",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "Assignments",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Assignments",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_OrderLines_RecipientSupplierId",
            schema: "spn",
            table: "OrderLines",
            column: "RecipientSupplierId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_OrderLines_Recipient",
            schema: "spn",
            table: "OrderLines",
            sql: "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_SpnNeeds_RecipientSupplierId",
            schema: "spn",
            table: "Needs",
            column: "RecipientSupplierId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Needs_Recipient",
            schema: "spn",
            table: "Needs",
            sql: "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Needs_SponsorNoPerson",
            schema: "spn",
            table: "Needs",
            sql: "\"RecipientSupplierId\" IS NULL OR (\"BeneficiaryId\" IS NULL AND \"NeedLineId\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_Events_RecipientSupplierId",
            schema: "spn",
            table: "Events",
            column: "RecipientSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_RecipientSupplierId",
            schema: "spn",
            table: "Assignments",
            column: "RecipientSupplierId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Assignments_Recipient",
            schema: "spn",
            table: "Assignments",
            sql: "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SPN-R: a need, assignment or order line for a sponsor has no family to fall back to - restore the pre-SPN-R dump.
        migrationBuilder.Sql("""
            DO $spnr$
            BEGIN
                IF EXISTS (SELECT 1 FROM spn."Needs" WHERE "RecipientSupplierId" IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM spn."Assignments" WHERE "RecipientSupplierId" IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM spn."OrderLines" WHERE "RecipientSupplierId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'SpnSponsorRecipient Down refused: sponsor-recipient rows exist; restore the pre-SPN-R dump';
                END IF;
            END
            $spnr$;
            """);

        migrationBuilder.DropIndex(
            name: "IX_OrderLines_RecipientSupplierId",
            schema: "spn",
            table: "OrderLines");

        migrationBuilder.DropCheckConstraint(
            name: "CK_OrderLines_Recipient",
            schema: "spn",
            table: "OrderLines");

        migrationBuilder.DropIndex(
            name: "IX_SpnNeeds_RecipientSupplierId",
            schema: "spn",
            table: "Needs");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Needs_Recipient",
            schema: "spn",
            table: "Needs");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Needs_SponsorNoPerson",
            schema: "spn",
            table: "Needs");

        migrationBuilder.DropIndex(
            name: "IX_Events_RecipientSupplierId",
            schema: "spn",
            table: "Events");

        migrationBuilder.DropIndex(
            name: "IX_Assignments_RecipientSupplierId",
            schema: "spn",
            table: "Assignments");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Assignments_Recipient",
            schema: "spn",
            table: "Assignments");

        migrationBuilder.DropColumn(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "OrderLines");

        migrationBuilder.DropColumn(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Needs");

        migrationBuilder.DropColumn(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Events");

        migrationBuilder.DropColumn(
            name: "RecipientSupplierId",
            schema: "spn",
            table: "Assignments");

        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "OrderLines",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "Needs",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "FamilyId",
            schema: "spn",
            table: "Assignments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
