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
#pragma warning restore AMS0002
}
