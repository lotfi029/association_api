using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MaterialWriteOffErrors
{
    public static readonly Error NotFound = Error.NotFound("MaterialWriteOff.NotFound", "Material write-off was not found.");
    public static readonly Error LineNotFound = Error.NotFound("MaterialWriteOff.LineNotFound", "Material write-off line was not found.");
    public static readonly Error NotDraft = Error.Conflict("MaterialWriteOff.NotDraft", "This write-off is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("MaterialWriteOff.NoItems", "A write-off needs at least one line before it can be confirmed.");

    public static readonly Error StockRowNotFound = Error.BadRequest(
        "MaterialWriteOff.StockRowNotFound", "No stock was found for this product/batch/warehouse combination.");

    public static readonly Error InsufficientStock = Error.Conflict(
        "MaterialWriteOff.InsufficientStock", "The write-off quantity exceeds what is currently on hand for this line.");
}
