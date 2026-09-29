namespace Finance.Domain.Reconciliations;

/// <summary>Plan §1, table 13. A bank-ledger row marked cleared on a statement. The primary key is the ledger row itself,
/// so a row can be cleared by one reconciliation only (409 <c>Reconciliation.ItemAlreadyCleared</c>). O8: cancelling the
/// reconciliation deletes its items (they were never approved), so the row can be cleared again.</summary>
internal sealed class ReconciliationItem
{
    private ReconciliationItem()
    {
    }

    public Guid LedgerEntryId { get; private set; }
    public Guid ReconciliationId { get; private set; }

    public static ReconciliationItem Create(Guid ledgerEntryId, Guid reconciliationId) =>
        new() { LedgerEntryId = ledgerEntryId, ReconciliationId = reconciliationId };
}
