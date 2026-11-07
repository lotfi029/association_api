using BuildingBlocks;
using Inventory.Domain.Enums;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

/// <summary>DS-A (A7): the shared predicates behind the create/update-header validators' source
/// rules (400 field errors). A missing source means <c>Any</c>.</summary>
internal static class DistributionSourceRules
{
    public static bool IsValid(string? source) => string.IsNullOrWhiteSpace(source) || EnumInput.TryParseDefined<DistributionSource>(source, out _);

    public static DistributionSource Parse(string? source) =>
        !string.IsNullOrWhiteSpace(source) && EnumInput.TryParseDefined(source, out DistributionSource parsed) ? parsed : DistributionSource.Any;

    public static bool IsSupplier(string? source) => IsValid(source) && Parse(source) == DistributionSource.Supplier;

    public static async Task<bool> IsActiveSupplierAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        IReadOnlyList<SupplierRef> found = await suppliers.GetAsync([supplierId], ct);
        return found.Count > 0 && found[0].IsActive;
    }
}
