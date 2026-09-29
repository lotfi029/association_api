using SharedKernel;

namespace Inventory.Domain.Lookups;

/// <summary>
/// The data-driven Money/Goods boundary (plan §2.6, owner decision 2026-09-22) - not a hardcoded
/// enum, so a third kind (a voucher, in-kind services, whatever the owner names next) is one
/// seeded row, not a code change. Seeded with exactly two rows in N1: Goods
/// (<see cref="RoutesToInventory"/> = true) and Money (false). A receipt is rejected at
/// confirmation (N6) if its chosen kind's <see cref="RoutesToInventory"/> is false - the boundary
/// with the Finance module (F6) is enforced there, at the one place a contribution turns into
/// stock, not by trusting the caller to only submit goods. A cash donation is recorded in Finance
/// as income, never as a receipt; a VENDOR's confirmed goods receipt raises
/// <c>VendorReceiptConfirmed</c>, from which Finance records a Draft expense (a donor's goods move no
/// money and raise nothing).
/// <para>
/// Gated behind <c>Settings.View</c>/<c>Settings.Update</c> like the other small lookups in this
/// module - no dedicated permission group.
/// </para>
/// </summary>
internal sealed class ContributionKind : Entity, IAuditable
{
    private ContributionKind()
    {
    }

    private ContributionKind(string nameAr, string? nameEn, bool routesToInventory)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        RoutesToInventory = routesToInventory;
    }

    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public bool RoutesToInventory { get; private set; }

    public static ContributionKind Create(string nameAr, string? nameEn, bool routesToInventory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new ContributionKind(nameAr, nameEn, routesToInventory);
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
