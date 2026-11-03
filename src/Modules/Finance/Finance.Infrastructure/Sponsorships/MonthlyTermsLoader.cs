using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Sponsorships;

/// <summary>SPM: one Monthly sponsorship with its terms (months, amount history, pauses) - the input of
/// <see cref="SponsorMonthRules"/>.</summary>
internal sealed record MonthlyRow(
    Guid Id, string Number, Guid SponsorSupplierId, Guid FamilyId, Guid? BeneficiaryId, Guid FundId, Guid? NeedLineId,
    SponsorshipStatus Status, decimal MonthlyAmount, MonthlyTerms Terms);

/// <summary>SPM: loads Monthly sponsorships and their terms set-based - three queries whatever the number of rows (the
/// sponsorships, then their amounts and pauses by id). The caller passes an already-scoped query.</summary>
internal static class MonthlyTermsLoader
{
    public static async Task<List<MonthlyRow>> LoadAsync(FinanceDbContext db, IQueryable<Sponsorship> scoped, CancellationToken ct)
    {
        var rows = await scoped.AsNoTracking()
            .Where(s => s.Model == SponsorshipModel.Monthly && s.Status != SponsorshipStatus.Draft)
            .Select(s => new
            {
                s.Id,
                s.Number,
                s.SponsorSupplierId,
                s.FamilyId,
                s.BeneficiaryId,
                s.FundId,
                s.NeedLineId,
                s.Status,
                MonthlyAmount = s.MonthlyAmount ?? s.Amount,
                StartMonth = s.StartMonth ?? s.StartDate,
                s.EndMonth,
            })
            .ToListAsync(ct);

        // S7: the amounts and pauses are read even for no row, so a request's command count never depends on the data.
        Guid[] ids = [.. rows.Select(r => r.Id)];
        ILookup<Guid, (DateOnly, decimal)> amounts = (await db.SponsorshipAmounts.AsNoTracking().Where(a => ids.Contains(a.SponsorshipId))
            .Select(a => new { a.SponsorshipId, a.FromMonth, a.Amount }).ToListAsync(ct))
            .ToLookup(a => a.SponsorshipId, a => (a.FromMonth, a.Amount));
        ILookup<Guid, (DateOnly, DateOnly?)> pauses = (await db.SponsorshipPauses.AsNoTracking().Where(p => ids.Contains(p.SponsorshipId))
            .Select(p => new { p.SponsorshipId, p.FromMonth, p.ToMonth }).ToListAsync(ct))
            .ToLookup(p => p.SponsorshipId, p => (p.FromMonth, p.ToMonth));
        return [.. rows.Select(r =>
        {
            List<(DateOnly, decimal)> a = [.. amounts[r.Id]];
            if (a.Count == 0)
            {
                a.Add((SponsorMonthRules.MonthOf(r.StartMonth), r.MonthlyAmount));
            }

            return new MonthlyRow(r.Id, r.Number, r.SponsorSupplierId, r.FamilyId, r.BeneficiaryId, r.FundId, r.NeedLineId, r.Status,
                r.MonthlyAmount, new MonthlyTerms(r.Id, r.Status, SponsorMonthRules.MonthOf(r.StartMonth), r.EndMonth, a, [.. pauses[r.Id]]));
        })];
    }
}
