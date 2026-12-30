using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261229215338_HrRoleArabicNameUnique : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // association_docs#265: the rule of RoleArabicName.IsUsedAsync, in the database: the Arabic name without the spaces around
        // it (the characters EF's Trim() takes off), letter for letter. A role without one is under no rule.
        // Two roles that already share a name (possible before association_docs#186) are not renamed here: the names are people's
        // own. The migration stops and names them, with nothing changed.
        migrationBuilder.Sql("""
            DO $$
            DECLARE shared text;
            BEGIN
                SELECT string_agg(format('«%s» (%s)', d.name_ar, d.codes), ', ' ORDER BY d.name_ar) INTO shared
                FROM (SELECT btrim("NameAr", E' \t\n\r') AS name_ar, string_agg("Name", ' / ' ORDER BY "Name") AS codes
                      FROM hr."AspNetRoles"
                      WHERE btrim("NameAr", E' \t\n\r') <> ''
                      GROUP BY 1 HAVING count(*) > 1) d;
                IF shared IS NOT NULL THEN
                    RAISE EXCEPTION 'HrRoleArabicNameUnique: more than one role has the same Arabic name: %. Give each its own on the roles page, then run the migration again.', shared;
                END IF;
            END
            $$;
            """);

        migrationBuilder.Sql("""
            CREATE UNIQUE INDEX "UX_AspNetRoles_NameAr" ON hr."AspNetRoles" (btrim("NameAr", E' \t\n\r'))
                WHERE btrim("NameAr", E' \t\n\r') <> '';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""DROP INDEX IF EXISTS hr."UX_AspNetRoles_NameAr";""");
}
