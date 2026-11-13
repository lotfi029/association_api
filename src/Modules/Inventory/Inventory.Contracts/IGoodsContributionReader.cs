namespace Inventory.Contracts;

/// <summary>INV3 P5: what a supplier or donor gave in goods (Donation receipts net of their returns) in a posting-date range.
/// <see cref="Value"/> is Σ the receipts' line amounts.</summary>
public sealed record GoodsContribution(Guid SupplierId, int Documents, decimal Value);

/// <summary>
/// INV3 P5 (plan): the goods side of a donor's giving, for another module (Finance's sponsor / donor views are the expected
/// consumer - none is wired yet). Batch-shaped (every contract that returns one also returns many) and AsNoTracking. A
/// supplier with nothing in the range is absent from the result.
/// </summary>
public interface IGoodsContributionReader
{
    Task<IReadOnlyList<GoodsContribution>> GetBySupplierAsync(IReadOnlyCollection<Guid> supplierIds, DateOnly? from, DateOnly? to, CancellationToken ct = default);
}
