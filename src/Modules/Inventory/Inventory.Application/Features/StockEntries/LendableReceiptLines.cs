using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>LR (plan §4.1, §11 "Receipt line for a lendable product"): a lendable line is a whole number of units (each
/// becomes an <c>AST_</c> unit at confirm); serials, when given, are one per unit, distinct and ≤ 100 characters.</summary>
internal static class LendableReceiptLines
{
    public const int MaxUnitsPerLine = 500;

    public static Result Check(Product product, decimal quantity, IReadOnlyList<string>? serials)
    {
        if (!product.IsLendable)
        {
            // RVF: serial numbers belong to lendable units only - a plain line kept any number of any length.
            return serials is { Count: > 0 } ? Result.Failure(StockEntryErrors.SerialCountMismatch) : Result.Success();
        }

        if (quantity != Math.Truncate(quantity) || quantity > MaxUnitsPerLine)
        {
            return Result.Failure(StockEntryErrors.QuantityMustBeInteger);
        }

        if (serials is null || serials.Count == 0)
        {
            return Result.Success();
        }

        bool valid = serials.Count == (int)quantity
            && serials.All(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= 100)
            && serials.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == serials.Count;
        return valid ? Result.Success() : Result.Failure(StockEntryErrors.SerialCountMismatch);
    }
}
