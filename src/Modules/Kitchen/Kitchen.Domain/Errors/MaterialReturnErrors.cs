using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MaterialReturnErrors
{
    public static readonly Error NotFound = Error.NotFound("MaterialReturn.NotFound", "Material return was not found.");
    public static readonly Error LineNotFound = Error.NotFound("MaterialReturn.LineNotFound", "Material return line was not found.");
    public static readonly Error NotDraft = Error.Conflict("MaterialReturn.NotDraft", "This return is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("MaterialReturn.NoItems", "A return needs at least one line before it can be confirmed.");

    public static readonly Error StockRowNotFound = Error.BadRequest(
        "MaterialReturn.StockRowNotFound", "No stock was found for this product/batch/warehouse combination.");

    public static readonly Error ExceedsAvailable = Error.Conflict(
        "MaterialReturn.ExceedsAvailable", "The return quantity exceeds what this stock row currently holds.");
}
