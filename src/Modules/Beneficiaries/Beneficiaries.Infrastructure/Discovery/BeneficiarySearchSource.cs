using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure.Discovery;

/// <summary>DA-2: the beneficiaries group — only with <c>Inventory.Beneficiaries.View</c> (beneficiaries carry no scope),
/// matched on the number and the Arabic name, active and inactive alike (the list shows both).</summary>
internal sealed class BeneficiarySearchSource(BeneficiariesDbContext db, ICurrentUser currentUser) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(BeneficiariesPermissions.Beneficiaries.View))
        {
            return [];
        }

        // FAM-A2: the family search - a member's name, BEN_FAM_ number or national id finds the family; the matched member
        // is named in the hit's subtitle.
        if (FamilySearch.For(text) is not FamilySearch.Pattern pattern)
        {
            return [];
        }

        List<SearchHit> hits = await FamilySearch.Apply(db, db.Beneficiaries.AsNoTracking(), pattern)
            .OrderBy(b => b.FullNameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new SearchHit(b.Id, b.FullNameAr, b.BeneficiaryNumber, "beneficiary"))
            .ToListAsync(ct);
        Dictionary<Guid, (Guid Id, string Number, string FullNameAr)> matched =
            await FamilySearch.MatchedMembersAsync(db, [.. hits.Select(h => h.Id)], pattern, ct);
        hits = [.. hits.Select(h => matched.TryGetValue(h.Id, out (Guid Id, string Number, string FullNameAr) m) ? h with { DetailAr = $"{h.DetailAr} · {m.FullNameAr} ({m.Number})" } : h)];

        return hits.Count == 0 ? [] : [new SearchGroup("beneficiaries", "الأسر", hits)];
    }
}
