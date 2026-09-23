using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class BatchErrors
{
    public static readonly Error NotFound = Error.NotFound("Batch.NotFound", "Batch was not found.");

    /// <summary>INV-FIX-2/C5(e). A receipt line matched an existing tracked batch
    /// (<c>(ProductId, BatchNumber)</c>) but named a DIFFERENT non-null expiry date or unit value
    /// than the batch already has - rejected rather than silently keeping the batch's own
    /// original values, so a genuine data-entry disagreement is never dropped without a trace.</summary>
    public static readonly Error AttributesConflict = Error.Conflict(
        "Batch.AttributesConflict", "This batch number already exists for this product with a different expiry date or unit value.");
}
