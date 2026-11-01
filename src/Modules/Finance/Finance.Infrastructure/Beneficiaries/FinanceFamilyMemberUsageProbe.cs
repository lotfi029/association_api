using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>FAM-A3 (plan §6): Finance's rows naming a family member - sponsorships by <c>MemberId</c>, every status (the
/// cancelled share reported apart, the BS-A8 shape). Org-wide by design: a member delete must see every fund.</summary>
internal sealed class FinanceFamilyMemberUsageProbe(FinanceDbContext db) : IFamilyMemberUsageProbe
{
#pragma warning disable AMS0002 // FAM-A3: a family member delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<BeneficiaryUsage>> CountAsync(Guid memberId, CancellationToken ct = default) =>
    [
        new("المالية", "كفالات", await db.Sponsorships.CountAsync(s => s.MemberId == memberId, ct),
            await db.Sponsorships.CountAsync(s => s.MemberId == memberId && s.Status == SponsorshipStatus.Cancelled, ct)),
    ];

    /// <summary>FAM-A5 (F1): Draft, Active and Suspended sponsorships naming the member (they keep generating installments
    /// and taking payments) - every fund, numbers only.</summary>
    public async Task<IReadOnlyList<LiveMemberUsage>> LiveAsync(Guid memberId, CancellationToken ct = default)
    {
        List<string> numbers = await db.Sponsorships.AsNoTracking()
            .Where(s => s.MemberId == memberId
                && (s.Status == SponsorshipStatus.Draft || s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended))
            .OrderBy(s => s.Number)
            .Select(s => s.Number)
            .ToListAsync(ct);
        return numbers.Count == 0 ? [] : [new("المالية", "كفالات نشطة", numbers)];
    }
#pragma warning restore AMS0002
}
