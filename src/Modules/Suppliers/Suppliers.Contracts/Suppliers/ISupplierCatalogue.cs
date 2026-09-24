namespace Suppliers.Contracts;

/// <summary>
/// split-sup-ben Phase 3, plan §2/C6. The whole supplier-catalogue report query
/// (<c>GetSupplierCatalogueReportHandler</c>, formerly Inventory's own N9-era
/// <c>PartyReports.cs</c>) moves here, since ordering (<c>SupplierId, Id</c>) and paging both
/// happen in SQL on columns this module now owns. Inventory's own report endpoint stays put
/// (plan §6 - report routes never move) and calls this to fill the page, resolving its own
/// <see cref="Guid"/>-typed <c>CategoryId</c> filter into a <paramref name="productIds"/> list
/// BEFORE calling this method (a category join belongs to Inventory's own <c>Products</c> table,
/// which this module cannot query).
/// <para>
/// <b><paramref name="productIds"/> is null-vs-empty significant</b>: <c>null</c> means "no
/// category filter was given," matching every row; an empty (but non-null) collection means "the
/// category filter resolved to zero products," matching NONE - collapsing the two would silently
/// widen a caller's own "nothing in this category" result to "everything" (C6's own recorded
/// finding).
/// </para>
/// </summary>
public interface ISupplierCatalogue
{
    Task<(IReadOnlyList<SupplierCatalogueEntry> Rows, int TotalCount)> GetPageAsync(
        Guid? supplierId, string? supplierType, IReadOnlyCollection<Guid>? productIds, int page, int pageSize,
        CancellationToken ct = default);
}

public sealed record SupplierCatalogueEntry(Guid SupplierId, Guid ProductId, string? SupplierSku, bool IsPreferred, decimal? LastKnownUnitValue);
