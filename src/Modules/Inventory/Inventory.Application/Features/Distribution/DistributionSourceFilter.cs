using Inventory.Domain.Batches;
using Inventory.Domain.Enums;

namespace Inventory.Application.Features.Distribution;

/// <summary>DS-A (§2.3): the one source rule, applied everywhere a beneficiary distribution picks a
/// batch - add-line FEFO, add-line override, confirm's re-allocation and the header-change
/// re-allocation, plus the <c>available-stock</c> read. <c>Any</c> → no filter; <c>Supplier</c> →
/// <c>ProductBatch.SupplierId == SourceSupplierId</c>; <c>Association</c> → <c>SupplierId == null</c>
/// (the unattributed batch positive adjustments and counts create). It filters batches, which the
/// caller joins to <c>Stock</c> - the same supplier-batch filter supplier returns already use.</summary>
internal static class DistributionSourceFilter
{
    public static IQueryable<ProductBatch> Apply(IQueryable<ProductBatch> batches, DistributionSource source, Guid? supplierId) => source switch
    {
        DistributionSource.Supplier => batches.Where(b => b.SupplierId == supplierId),
        DistributionSource.Association => batches.Where(b => b.SupplierId == null),
        _ => batches,
    };

    public static IQueryable<ProductBatch> Apply(IQueryable<ProductBatch> batches, Domain.Distribution.Distribution distribution) =>
        Apply(batches, distribution.Source, distribution.SourceSupplierId);

    /// <summary>The same rule for one batch already in hand (an override choice).</summary>
    public static bool Matches(Guid? batchSupplierId, DistributionSource source, Guid? supplierId) => source switch
    {
        DistributionSource.Supplier => batchSupplierId == supplierId,
        DistributionSource.Association => batchSupplierId is null,
        _ => true,
    };
}
