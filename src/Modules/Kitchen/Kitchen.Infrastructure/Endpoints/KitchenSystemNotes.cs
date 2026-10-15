using System.Collections.Frozen;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>
/// API-POLISH (R-1). The one Arabic table for the fixed text the application itself writes into the production order
/// status history (<c>ProductionOrderStatusChanged</c>'s note) and for the untracked-batch placeholder, mapped at READ time
/// by the R1 builder (<c>ProductionReportBuilder</c>) - so the R1 JSON and its CSV (<see cref="ProductionReportCsv"/>)
/// both carry Arabic. Stored rows are never updated (BR-007; the history table is insert-only) and new writes keep the
/// literals: they are stable keys, like <c>Error.Code</c>, and <see cref="Migrated"/> and the <c>(none)</c> batch number
/// are compared in their stored form (the builder's incomplete-timeline test; Inventory's index filters and
/// <c>BatchResolver</c>; the web). A new system note written anywhere in Kitchen gets a row here. An unknown note (none
/// is user-entered today) passes through unchanged. Sibling of <see cref="KitchenCsvLabels"/> (enum values).
/// <para>
/// Twin: association_web <c>src/app/features/kitchen/reports-production/report-format.ts</c> - <c>arabicNote</c> shows a
/// note only when it has Arabic text (so these notes now show on the R1 page, where the Latin ones were hidden) and
/// <c>batchLabel</c> maps <c>(none)</c> to the same «بدون دفعة»; <c>ui/status-flow/status-flow.ts</c> renders no notes.
/// An Arabic change here updates both repos.
/// </para>
/// </summary>
internal static class KitchenSystemNotes
{
    /// <summary>The SE-A2 migration's synthetic history row (<c>SESplitRelease</c>) - compared raw by the R1 builder.</summary>
    public const string Migrated = "migrated";

    /// <summary>Inventory's <c>ProductBatch.UntrackedBatchNumber</c> (ADR-INV-003's implicit batch), copied into Kitchen's
    /// delivery and stock rows; Kitchen can't reference <c>Inventory.Domain</c>, so the literal is repeated here.</summary>
    private const string UntrackedBatchNumber = "(none)";

    /// <summary><c>TopUpService</c>: <c>top-up {request number}</c>.</summary>
    private const string TopUpPrefix = "top-up ";

    /// <summary>KX (X-D12): <c>ProductionOrder.ReopenForExtra</c> - <c>extra {KXR_ number}</c> when an approved extra moves a
    /// Ready order back to AwaitingMaterials.</summary>
    public const string ExtraPrefix = "extra ";

    /// <summary>Every fixed note, with where it is written.</summary>
    private static readonly FrozenDictionary<string, string> Notes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["created"] = "أُنشئ", // ProductionOrder.Create
        ["materials in"] = "وصلت المواد", // ProductionOrder.MarkReady (readiness, by the system)
        [Migrated] = "منقول من النظام السابق", // SESplitRelease migration
        ["released"] = "أُطلق الأمر", // PlanReleaseService (AwaitMaterials)
        ["purchase requested"] = "طُلب الشراء", // ProductionOrder.AwaitPurchase
        ["request rejected"] = "رُفض طلب المواد", // ProductionOrder.MarkMaterialsRejected
        ["re-requested"] = "أُعيد طلب المواد", // ProductionOrder.ReawaitMaterials
        ["purchase order cancelled"] = "أُلغي أمر الشراء", // PurchaseOrderCancelledHandler (DetachPurchase)
        ["purchase received - nothing to request"] = "استُلم أمر الشراء - لا مواد تُطلب", // TopUpService
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>A status-history note in Arabic; <c>top-up KMR_…</c> → «طلب استكمال KMR_…»; null and unknown notes unchanged.</summary>
    public static string? Note(string? note)
    {
        if (note is null)
        {
            return null;
        }

        if (Notes.TryGetValue(note, out string? arabic))
        {
            return arabic;
        }

        if (note.StartsWith(ExtraPrefix, StringComparison.Ordinal))
        {
            return $"مادة إضافية {note[ExtraPrefix.Length..]}";
        }

        return note.StartsWith(TopUpPrefix, StringComparison.Ordinal) ? $"طلب استكمال {note[TopUpPrefix.Length..]}" : note;
    }

    /// <summary>KXF-6 (P5): an extras-history note in Arabic. Extras store Arabic notes (every writer, and since KXF-6 the
    /// create row too, <c>ProductionExtra.CreatedNote</c>); the one key left in stored rows is the create row's
    /// <c>"created"</c> from before KXF-6, read as «أُنشئ الطلب». Kept apart from <see cref="Note"/> on purpose: an order's
    /// <c>"created"</c> reads «أُنشئ» (R1, csv1, the R4 baseline), and one key can't carry two words. Anything else passes
    /// through unchanged.</summary>
    public static string? ExtraNote(string? note) => note == "created" ? "أُنشئ الطلب" : note;

    /// <summary>A batch number for display: <c>(none)</c> → «بدون دفعة»; a real batch number unchanged.</summary>
    public static string? Batch(string? batchNumber) => batchNumber == UntrackedBatchNumber ? "بدون دفعة" : batchNumber;
}
