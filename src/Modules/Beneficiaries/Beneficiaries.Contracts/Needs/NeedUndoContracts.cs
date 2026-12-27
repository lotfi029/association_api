using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts.Needs;

// «عكس» from a need (association_docs #16): the answer of Inventory's and Finance's undo calls, the same shape for both.

/// <summary>A finished document the undo reverses. A document may serve several needs; all of them are reversed with it.</summary>
public sealed record NeedUndoDocument(string DocType, Guid Id, string Number);

/// <summary>A need the undo reverses. One the caller can't read (health-sensitive) has <see cref="Hidden"/> true and nothing
/// else.</summary>
public sealed record NeedUndoNeed(Guid? Id, string? Number, bool Hidden, Guid? ItemId, decimal? Quantity, decimal? Amount);

/// <summary><see cref="Finishes"/>: the undo is (or, in a preview, would be) complete; false = a Draft reversal waits for
/// someone who may post it. <see cref="WaitingNumber"/>: a Draft reversal already there, which the undo would finish.</summary>
public sealed record NeedUndoResult(
    IReadOnlyList<NeedUndoDocument> Documents, IReadOnlyList<NeedUndoNeed> Needs, bool Finishes, string? WaitingNumber = null);

/// <summary>POST /api/inventory/stock-issues/undo-need: cancels every submitted issue connected to the need, all or nothing.</summary>
public sealed record UndoNeedIssuesCommand(Guid NeedId, string Reason, bool Preview = false) : ICommand<NeedUndoResult>;

/// <summary>POST /api/finance/expenses/undo-need: reverses the need's expense and posts the reversal, all or nothing.</summary>
public sealed record UndoNeedExpenseCommand(Guid NeedId, string Reason, bool Preview = false, ShortFundAnswer? Consent = null) : ICommand<NeedUndoResult>;

public static class NeedUndoNeeds
{
    /// <summary>The needs as the caller may see them: the readable ones by number, then one hidden row for each of the others.</summary>
    public static IReadOnlyList<NeedUndoNeed> Of(IReadOnlyCollection<Guid> ids, IReadOnlyList<NeedRef> visible) =>
        [.. visible.OrderBy(n => n.Number, StringComparer.Ordinal).Select(n => new NeedUndoNeed(n.Id, n.Number, false, n.ItemId, n.Quantity, n.Amount)),
         .. Enumerable.Repeat(new NeedUndoNeed(null, null, true, null, null, null), ids.Count - visible.Count)];
}
