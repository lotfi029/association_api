using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

internal static class FamilyHousehold
{
    /// <summary>The household and every family merged into it (R6: their finished records stay on them), or null when it doesn't exist.</summary>
    public static async Task<IReadOnlyList<Guid>?> IdsAsync(BeneficiariesDbContext db, Guid id, CancellationToken ct)
    {
        if (!await db.Families.AnyAsync(f => f.Id == id, ct))
        {
            return null;
        }

        List<Guid> ids = [id];
        List<Guid> frontier = [id];
        for (int depth = 0; depth < 10 && frontier.Count > 0; depth++)
        {
            List<Guid> current = frontier;
            frontier = await db.Families.Where(f => f.MergedIntoId != null && current.Contains(f.MergedIntoId.Value)).Select(f => f.Id).ToListAsync(ct);
            ids.AddRange(frontier.Where(f => !ids.Contains(f)));
        }

        return ids;
    }
}
