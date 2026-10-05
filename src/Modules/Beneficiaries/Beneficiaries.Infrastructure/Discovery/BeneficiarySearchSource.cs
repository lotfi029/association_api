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

        string pattern = LikePattern.Contains(text)!;
        List<SearchHit> hits = await db.Beneficiaries.AsNoTracking()
            .Where(b => EF.Functions.ILike(b.BeneficiaryNumber, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(b.FullNameAr, pattern, LikePattern.EscapeChar))
            .OrderBy(b => b.FullNameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new SearchHit(b.Id, b.FullNameAr, b.BeneficiaryNumber, "beneficiary"))
            .ToListAsync(ct);

        return hits.Count == 0 ? [] : [new SearchGroup("beneficiaries", "المستفيدون", hits)];
    }
}
