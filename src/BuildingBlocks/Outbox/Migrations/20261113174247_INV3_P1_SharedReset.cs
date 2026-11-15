using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildingBlocks.Outbox.Migrations;

/// <inheritdoc />
public partial class INV3_P1_SharedReset : Migration
{
    /// <summary>
    /// INV3 P1 (plan §3): the shared rows that belong to Inventory go with its data. The outbox rows of events declared
    /// by Inventory.Contracts and the inbox rows of Inventory's handlers are deleted; rows of events Inventory published
    /// under another module's contract (Finance's VendorReceipt*, Kitchen's MaterialsIssuedToKitchen) stay - they are
    /// the consumers' record. The audit rows of the inv schema are deleted (audit_logs.module holds the schema name).
    /// Kept in the shared context's own migration: a module's migration touches only its own schema.
    /// </summary>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            DELETE FROM shared.outbox_messages WHERE type LIKE 'Inventory.%';
            DELETE FROM shared.inbox_messages WHERE handler_name LIKE 'Inventory.%';
            DELETE FROM shared.audit_logs WHERE module = 'inv';
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("INV3_P1_SharedReset deleted rows; restore the pre-INV3 pg_dump instead (PROGRESS ## INV3-P1).");
}
