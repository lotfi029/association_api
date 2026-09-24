using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INVFIX5SettingsAuditCollationTruncateGuard : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // INV-FIX-5/M10/C9: created here too, not only relied on from Hr's own InitialHr
        // migration - IF NOT EXISTS makes this a safe no-op when Hr's migration already
        // created it (the normal case, both modules sharing one database), but a hypothetical
        // deploy of only the Inventory migrations must not depend on Hr's ever having run.
        migrationBuilder.Sql(
            "CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true);");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Warehouses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "UnitsOfMeasure",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Suppliers",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "SocialStatuses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        // INV-FIX-5/M2: no AddColumn/DropColumn pair for "xmin" here, unlike the scaffolded
        // output - HR's own FIX-2 precedent (RefreshTokenConfiguration.cs) hand-emptied an
        // identical pair after finding the literal ALTER TABLE fails
        // ("column name \"xmin\" conflicts with a system column name", Postgres reserves it on
        // every table already). Re-verified here on the CURRENT tool/provider versions before
        // writing anything: `dotnet ef migrations script` for this exact migration emits no ALTER
        // TABLE for "xmin" at all (the provider now recognizes and skips a rowversion-mapped
        // "xmin" shadow property) - a real behavior difference from FIX-2's own finding, not
        // assumed unchanged. The AddColumn/DropColumn calls are removed anyway, matching FIX-2's
        // own defensive shape, rather than depending on an undocumented provider special case that
        // could differ again on a future Npgsql version - this migration exists only so the EF
        // model snapshot records the new shadow property (SettingConfiguration.cs).

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Products",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "ProductCategories",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "ContributionKinds",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "CaseTypes",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        migrationBuilder.AlterColumn<string>(
            name: "FullNameAr",
            schema: "inv",
            table: "Beneficiaries",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            collation: "ar_eg_icu",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150);

        // INV-FIX-5/M11: N1's own StockTransactions immutability trigger (BEFORE UPDATE OR
        // DELETE) does not fire for TRUNCATE - a separate statement-level trigger, reusing the
        // same unconditional-RAISE function (it references neither NEW nor OLD, so it is valid
        // at both row and statement level).
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_stock_transactions_no_truncate
            BEFORE TRUNCATE ON inv."StockTransactions"
            FOR EACH STATEMENT EXECUTE FUNCTION inv.stock_transactions_immutable();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_stock_transactions_no_truncate ON inv.\"StockTransactions\";");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Warehouses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "UnitsOfMeasure",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Suppliers",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "SocialStatuses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "Products",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "ProductCategories",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "ContributionKinds",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "NameAr",
            schema: "inv",
            table: "CaseTypes",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");

        migrationBuilder.AlterColumn<string>(
            name: "FullNameAr",
            schema: "inv",
            table: "Beneficiaries",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldCollation: "ar_eg_icu");
    }
}
