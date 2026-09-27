namespace Inventory.Domain.Enums;

/// <summary>DS-A (A1): which stock a beneficiary distribution may draw from, within its warehouse.
/// <see cref="Any"/> keeps FEFO across every source (the behaviour before DS); <see cref="Supplier"/>
/// restricts it to batches whose <c>ProductBatch.SupplierId</c> is the chosen supplier or donor;
/// <see cref="Association"/> restricts it to the unattributed stock (<c>SupplierId = null</c>, e.g.
/// positive adjustments) - «مخزون الجمعية (بدون مورد)».</summary>
internal enum DistributionSource : byte
{
    Any = 0,
    Supplier = 1,
    Association = 2,
}
