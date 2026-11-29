using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>RVF (H5): the sponsorships naming a need line - every status, the running ones apart. Org-wide, numbers only.</summary>
internal sealed class FinanceNeedLineUsageProbe(FinanceDbContext db) : INeedLineUsageProbe
{
#pragma warning disable AMS0002 // RVF: a need-line delete / close check - org-wide by design, numbers only.
    public async Task<NeedLineUsage> GetAsync(Guid lineId, CancellationToken ct = default)
    {
        var rows = await db.Sponsorships.AsNoTracking().Where(s => s.NeedLineId == lineId)
            .OrderBy(s => s.Number).Select(s => new { s.Number, Live = s.Status == SponsorshipStatus.Draft || s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended }).ToListAsync(ct);

        // SE-1: an enrollment for this need line (not one moved in from a sponsorship - that one is counted above).
        var enrolled = await (
            from e in db.ProgramEnrollments.AsNoTracking()
            join p in db.Programs on e.ProgramId equals p.Id
            where e.NeedLineId == lineId && e.SponsorshipId == null
            orderby p.Number
            select new { p.Number, Live = e.Status != Domain.Programs.EnrollmentStatus.Exited }).ToListAsync(ct);
        rows.AddRange(enrolled.Select(r => new { r.Number, r.Live }));

        // SE-2: a support entry naming the line (its program's number; a paused one still counts as running).
        var supported = await (
            from x in db.SupportEntries.AsNoTracking()
            join p in db.Programs on x.ProgramId equals p.Id
            where x.NeedLineId == lineId
            orderby p.Number
            select new { p.Number, Live = x.Status != Domain.Programs.SupportEntryStatus.Ended }).ToListAsync(ct);
        rows.AddRange(supported.Select(r => new { r.Number, r.Live }));
        return new NeedLineUsage("المالية", "كفالات", [.. rows.Select(r => r.Number).Distinct()],
            [.. rows.Where(r => r.Live).Select(r => r.Number).Distinct()]);
    }
#pragma warning restore AMS0002
}
