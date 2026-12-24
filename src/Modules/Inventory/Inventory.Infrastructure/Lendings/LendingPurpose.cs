using Beneficiaries.Contracts;
using BuildingBlocks;

namespace Inventory.Infrastructure.Lendings;

/// <summary>
/// LR-FIX-1 (D15, FC F4): a lending whose purpose is health data shows its free-text purpose only to a caller holding
/// <c>Inventory.Beneficiaries.Members.Health</c>; anyone else reads «غرض محجوب (بيانات صحية)». That is for the Inventory lending
/// pages (the list, the detail, the pledge PDF): the storekeeper must see the device to manage it. The household reads
/// (<see cref="LendingDirectory"/>: the tabs, counts, CSV and statement) leave the whole lending out instead. NWF: the flag is stored on
/// the lending (<c>PurposeIsSensitive</c>, set by the migration from the old sensitive need lines), not looked up.
/// </summary>
internal static class LendingPurpose
{
    public const string Hidden = "غرض محجوب (بيانات صحية)";

    public static bool CanSeeHealth(ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Members.Health);

    public static string Show(string purpose, bool sensitive, bool health) => sensitive && !health ? Hidden : purpose;
}
