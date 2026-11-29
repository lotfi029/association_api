using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>FAM-A3 (plan §6): Finance's rows naming a family member - sponsorships by <c>BeneficiaryId</c>, every status (the
/// cancelled share reported apart, the BS-A8 shape). Org-wide by design: a member delete must see every fund.</summary>
internal sealed class FinanceBeneficiaryUsageProbe(FinanceDbContext db) : IBeneficiaryUsageProbe
{
#pragma warning disable AMS0002 // FAM-A3: a family member delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid memberId, CancellationToken ct = default) =>
    [
        new("المالية", "كفالات", await db.Sponsorships.CountAsync(s => s.BeneficiaryId == memberId, ct),
            await db.Sponsorships.CountAsync(s => s.BeneficiaryId == memberId && s.Status == SponsorshipStatus.Cancelled, ct)),
        new("المالية", "تسجيلات في برامج", await db.ProgramEnrollments.CountAsync(e => e.BeneficiaryId == memberId && e.SponsorshipId == null, ct),
            await db.ProgramEnrollments.CountAsync(e => e.BeneficiaryId == memberId && e.SponsorshipId == null && e.Status == Domain.Programs.EnrollmentStatus.Exited, ct)),
    ];

    /// <summary>FAM-A5 (F1): Draft, Active and Suspended sponsorships naming the member (they keep generating installments
    /// and taking payments) - every fund, numbers only.</summary>
    public async Task<IReadOnlyList<LiveBeneficiaryUsage>> LiveAsync(Guid memberId, CancellationToken ct = default)
    {
        List<string> numbers = await db.Sponsorships.AsNoTracking()
            .Where(s => s.BeneficiaryId == memberId
                && (s.Status == SponsorshipStatus.Draft || s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended))
            .OrderBy(s => s.Number)
            .Select(s => s.Number)
            .ToListAsync(ct);
        List<string> programs = await (
            from e in db.ProgramEnrollments.AsNoTracking()
            join p in db.Programs on e.ProgramId equals p.Id
            where e.BeneficiaryId == memberId && e.SponsorshipId == null && e.Status != Domain.Programs.EnrollmentStatus.Exited
            orderby p.Number
            select p.Number).Distinct().ToListAsync(ct);
        List<LiveBeneficiaryUsage> usages = [];
        if (numbers.Count > 0)
        {
            usages.Add(new("المالية", "كفالات نشطة", numbers));
        }

        if (programs.Count > 0)
        {
            usages.Add(new("المالية", "تسجيلات نشطة في برامج", programs));
        }

        return usages;
    }
#pragma warning restore AMS0002
}
