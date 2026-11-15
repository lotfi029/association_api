using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_P1_Reset : Migration
{
    /// <summary>
    /// INV3 P1 (plan §3, owner D11): removes every Inventory row on every database it runs on - deploy only together
    /// with the kitchen and web V3 plans (PROGRESS ## INV3 release gates). Take a pg_dump first; the Down cannot bring
    /// the data back. The insert-only ledgers' triggers refuse TRUNCATE, so their user triggers are switched off for
    /// this one statement and switched on again in the same transaction. The schema stays as it is; P2/P3 replace it.
    /// <c>inv_legacy</c> (INV2 D9, the nine old documents) is dropped: "remove all old data" (owner C6).
    /// </summary>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            ALTER TABLE inv."StockTransactions" DISABLE TRIGGER USER;
            ALTER TABLE inv."LendableUnitEvents" DISABLE TRIGGER USER;
            ALTER TABLE inv."LendingPeriodChanges" DISABLE TRIGGER USER;
            DO $INV3$
            DECLARE t text; s text;
            BEGIN
                SELECT string_agg(format('inv.%I', tablename), ', ' ORDER BY tablename) INTO t
                FROM pg_tables WHERE schemaname = 'inv' AND tablename <> '__EFMigrationsHistory';
                IF t IS NOT NULL THEN
                    EXECUTE 'TRUNCATE TABLE ' || t || ' RESTART IDENTITY CASCADE';
                END IF;
                FOR s IN SELECT sequence_name FROM information_schema.sequences WHERE sequence_schema = 'inv' LOOP
                    EXECUTE format('ALTER SEQUENCE inv.%I RESTART WITH 1', s);
                END LOOP;
            END
            $INV3$;
            ALTER TABLE inv."StockTransactions" ENABLE TRIGGER USER;
            ALTER TABLE inv."LendableUnitEvents" ENABLE TRIGGER USER;
            ALTER TABLE inv."LendingPeriodChanges" ENABLE TRIGGER USER;
            DROP SCHEMA IF EXISTS inv_legacy CASCADE;
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("INV3_P1_Reset deleted every inventory row; restore the pre-INV3 pg_dump instead (PROGRESS ## INV3-P1).");
}
