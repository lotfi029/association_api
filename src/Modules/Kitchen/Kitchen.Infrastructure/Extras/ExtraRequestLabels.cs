using Kitchen.Contracts.Requests;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KXF-4 (N2): the ONE place a material request's extra info is read - the extra's <c>KXR_</c> number, the meal it was
/// raised on, and its reason - for the Kitchen request reads and Inventory's open kitchen requests (through
/// <c>IKitchenRequestReader</c>). <see cref="Purpose"/> is what every read puts on the request: <c>"Extra"</c> for an
/// extra's request, null otherwise (so no new JSON key appears on any other request).
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): the extra ids come from requests the caller
/// already read - through <c>ApplyKitchenScope</c> (the Kitchen reads) or Inventory's org-wide request reader - and only
/// those extras' labels are returned (no money, no quantities).</para>
/// </summary>
internal static class ExtraRequestLabels
{
    public static string? Purpose(MaterialRequestPurpose purpose) =>
        purpose == MaterialRequestPurpose.Extra ? purpose.ToString() : null;

#pragma warning disable AMS0002 // labels for requests the caller already read in scope (or org-wide for Inventory) - see class doc comment
    public static async Task<IReadOnlyDictionary<Guid, MaterialRequestExtraInfo>> GetAsync(
        KitchenDbContext db, IEnumerable<Guid?> extraIds, CancellationToken ct)
    {
        Guid[] ids = [.. extraIds.Where(id => id is not null).Select(id => id!.Value).Distinct()];
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, MaterialRequestExtraInfo>();
        }

        var rows = await (
            from e in db.ProductionExtras.AsNoTracking()
            where ids.Contains(e.Id)
            join m in db.Meals.AsNoTracking() on e.MealId equals m.Id
            select new { e.Id, e.Number, m.NameAr, e.ReasonCategory, e.ReasonText })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => new MaterialRequestExtraInfo(r.Number, r.NameAr, r.ReasonCategory.ToString(), r.ReasonText));
    }
#pragma warning restore AMS0002

    /// <summary>The extra info for one request: only an extra's request has one.</summary>
    public static MaterialRequestExtraInfo? For(
        IReadOnlyDictionary<Guid, MaterialRequestExtraInfo> labels, MaterialRequestPurpose purpose, Guid? sourceExtraId) =>
        purpose == MaterialRequestPurpose.Extra && sourceExtraId is { } id ? labels.GetValueOrDefault(id) : null;
}
