using Beneficiaries.Contracts;
using BuildingBlocks;

namespace Inventory.Infrastructure.Lendings;

/// <summary>
/// LR-FIX-1 (D15, FC F4): a lending pointed at a need line under a sensitive (health) root shows its free-text purpose only to
/// a caller holding <c>Inventory.Beneficiaries.Members.Health</c>; anyone else reads «غرض محجوب (بيانات صحية)». The one
/// place every purpose read (the lendings list and detail, the pledge PDF, the household tabs, CSV and statement) asks.
/// </summary>
internal static class LendingPurpose
{
    public const string Hidden = "غرض محجوب (بيانات صحية)";

    /// <summary>The need lines among <paramref name="lineIds"/> whose purpose the caller may not read (empty with Health).</summary>
    public static async Task<HashSet<Guid>> HiddenLinesAsync(
        INeedLineDirectory needLines, ICurrentUser user, IEnumerable<Guid?> lineIds, CancellationToken ct)
    {
        if (user.HasPermission(BeneficiariesPermissions.Members.Health))
        {
            return [];
        }

        Guid[] ids = [.. lineIds.OfType<Guid>().Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        // LR-FIX-3: fail closed - a line the directory no longer returns (deleted) is hidden too.
        HashSet<Guid> open = [.. (await needLines.GetAsync(ids, includeSensitive: true, ct)).Where(l => !l.IsSensitive).Select(l => l.Id)];
        return [.. ids.Where(id => !open.Contains(id))];
    }

    public static string Show(string purpose, Guid? lineId, HashSet<Guid> hidden) => lineId is { } id && hidden.Contains(id) ? Hidden : purpose;
}
