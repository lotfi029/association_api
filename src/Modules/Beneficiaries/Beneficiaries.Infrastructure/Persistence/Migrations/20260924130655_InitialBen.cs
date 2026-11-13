using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>
/// split-sup-ben Phase 4, plan §4 (C3 migration layout). <b>Hand-edited</b>: generated normally so
/// the model snapshot is correct, then <see cref="Up"/>'s body replaced wholesale - the tables
/// already exist in <c>inv</c> (created by N1/N5), so this moves them
/// (<c>ALTER TABLE ... SET SCHEMA</c>, never drops and recreates - ids, rows, indexes and
/// <c>xmin</c> all survive intact) rather than the scaffolded <c>CreateTable</c>/<c>CreateIndex</c>
/// calls, which would fail outright against a database where all four tables already exist.
/// <c>ben_number_seq</c> moves too - Phase 0's own C7 finding: the sequence is not column-owned
/// (confirmed by a <c>pg_depend</c> query returning 0 rows), so it needs an explicit
/// <c>ALTER SEQUENCE ... SET SCHEMA</c>, not a model-level <c>HasSequence</c> declaration (nothing
/// in this model ever referenced it - it is read purely through raw ADO.NET,
/// <see cref="Beneficiaries.Infrastructure.DocumentNumbering"/>).
/// </summary>
public partial class InitialBen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ben");

        migrationBuilder.Sql("ALTER TABLE inv.\"SocialStatuses\" SET SCHEMA ben;");
        migrationBuilder.Sql("ALTER TABLE inv.\"CaseTypes\" SET SCHEMA ben;");
        migrationBuilder.Sql("ALTER TABLE inv.\"Beneficiaries\" SET SCHEMA ben;");
        migrationBuilder.Sql("ALTER TABLE inv.\"BeneficiaryNeeds\" SET SCHEMA ben;");
        migrationBuilder.Sql("ALTER SEQUENCE inv.ben_number_seq SET SCHEMA ben;");

        // D-SPL-6: no foreign key between schemas. This constraint pointed at inv."Products"
        // before the move; left in place, SET SCHEMA alone would make it a cross-schema FK, which
        // this split deliberately does not keep - ProductId's existence is checked at write time
        // via IProductDirectory instead (CreateNeedHandler).
        // INV3 P7: IF EXISTS - on a fresh database INV3_P2_Masters (Inventory, earlier in SchemaOrder) already dropped it.
        migrationBuilder.Sql("ALTER TABLE ben.\"BeneficiaryNeeds\" DROP CONSTRAINT IF EXISTS \"FK_BeneficiaryNeeds_Products_ProductId\";");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Re-add the FK BEFORE moving the tables back - plan §4's own ordering rule, same as
        // InitialSup's own Down().
        migrationBuilder.Sql(
            "ALTER TABLE ben.\"BeneficiaryNeeds\" ADD CONSTRAINT \"FK_BeneficiaryNeeds_Products_ProductId\" "
            + "FOREIGN KEY (\"ProductId\") REFERENCES inv.\"Products\" (\"Id\") ON DELETE RESTRICT;");

        migrationBuilder.Sql("ALTER SEQUENCE ben.ben_number_seq SET SCHEMA inv;");
        migrationBuilder.Sql("ALTER TABLE ben.\"BeneficiaryNeeds\" SET SCHEMA inv;");
        migrationBuilder.Sql("ALTER TABLE ben.\"Beneficiaries\" SET SCHEMA inv;");
        migrationBuilder.Sql("ALTER TABLE ben.\"CaseTypes\" SET SCHEMA inv;");
        migrationBuilder.Sql("ALTER TABLE ben.\"SocialStatuses\" SET SCHEMA inv;");
    }
}
