using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>FAM-A3 (FAMILIES-PLAN §2.5): <c>fin.Sponsorships.MemberId</c> - the optional named family member, a bare
/// Guid into <c>ben.FamilyMembers</c> with no FK (the cross-module convention). Additive only; Down refuses while any
/// sponsorship names a member (dropping the column would lose which member it is for).</summary>
public partial class FAMSponsorshipMember : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "MemberId",
            schema: "fin",
            table: "Sponsorships",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_MemberId",
            schema: "fin",
            table: "Sponsorships",
            column: "MemberId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM fin."Sponsorships" WHERE "MemberId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'FAMSponsorshipMember.Down: sponsorships name a family member - restore the pre-FAM dump instead';
                END IF;
            END $$;
            """);

        migrationBuilder.DropIndex(
            name: "IX_Sponsorships_MemberId",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "MemberId",
            schema: "fin",
            table: "Sponsorships");
    }
}
