using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FAMSponsorshipEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SponsorshipEvents",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceEventId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                FromBeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                ToBeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                MemberId = table.Column<Guid>(type: "uuid", nullable: true),
                Outcome = table.Column<byte>(type: "smallint", nullable: false),
                Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipEvents", x => x.Id);
                table.CheckConstraint("CK_SponsorshipEvents_Kind", "\"Kind\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_SponsorshipEvents_Outcome", "\"Outcome\" BETWEEN 1 AND 2");
                table.ForeignKey(
                    name: "FK_SponsorshipEvents_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipEvents_SponsorshipId_SourceEventId",
            schema: "fin",
            table: "SponsorshipEvents",
            columns: new[] { "SponsorshipId", "SourceEventId" },
            unique: true);

        // FAM-A4: insert-only, the ContactLog shape (FinanceR2) - a row trigger for UPDATE/DELETE and a statement trigger
        // for TRUNCATE; REVOKE for the least-privilege role (99-grants.sql repeats it for ams_app).
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.sponsorship_events_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'fin.SponsorshipEvents is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_sponsorship_events_immutable
            BEFORE UPDATE OR DELETE ON fin."SponsorshipEvents"
            FOR EACH ROW EXECUTE FUNCTION fin.sponsorship_events_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_sponsorship_events_no_truncate
            BEFORE TRUNCATE ON fin."SponsorshipEvents"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.sponsorship_events_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"SponsorshipEvents\" FROM PUBLIC;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never drop recorded history: refuse while any family change has reached a sponsorship.
        migrationBuilder.Sql(
            """
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM fin."SponsorshipEvents") THEN
                    RAISE EXCEPTION 'FAMSponsorshipEvents Down refused: fin.SponsorshipEvents holds history. Restore the pre-FAM dump instead.';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable(
            name: "SponsorshipEvents",
            schema: "fin");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.sponsorship_events_immutable();");
    }
}
