using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using Inventory.Contracts.Needs;

namespace Inventory.Application.Features.Needs;

/// <summary>NWF N3/N5 (05): the need chips of an Inventory document - one need-directory call. A need the caller can't
/// read (health-sensitive without Members.Health) becomes a hidden chip with no id and no number.</summary>
internal static class NeedChips
{
    public static async Task<IReadOnlyList<DocumentNeedChip>> ForAsync(
        INeedDirectory directory, ICurrentUser user, IEnumerable<Guid?> needIds, CancellationToken ct)
    {
        Guid[] ids = [.. needIds.OfType<Guid>().Distinct().Order()];
        if (ids.Length == 0)
        {
            return [];
        }

        // A caller who can't read needs at all (no Inventory.Beneficiaries.View) gets every chip hidden: no id, no number.
        Dictionary<Guid, string> visible = !user.HasPermission(BeneficiariesPermissions.Beneficiaries.View)
            ? []
            : (await directory.GetAsync(ids, user.HasPermission(BeneficiariesPermissions.Members.Health), ct)).ToDictionary(n => n.Id, n => n.Number);
        return [.. ids.Where(visible.ContainsKey).Select(id => new DocumentNeedChip(id, visible[id], false)).OrderBy(c => c.Number, StringComparer.Ordinal)
            .Concat(ids.Where(id => !visible.ContainsKey(id)).Select(_ => new DocumentNeedChip(null, null, true)))];
    }
}
