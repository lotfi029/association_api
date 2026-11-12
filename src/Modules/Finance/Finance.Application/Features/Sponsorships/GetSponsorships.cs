using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

internal sealed class GetSponsorshipsValidator : AbstractValidator<GetSponsorshipsQuery>
{
    public GetSponsorshipsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out SponsorshipStatus _)).WithMessage("حالة الكفالة غير معروفة.");
    }
}

/// <summary>Finance.Sponsorships.View. The sponsorships in scope with their FR-34 totals, filtered by status, sponsor,
/// beneficiary and "overdue only". The totals of the whole filtered set come from one batch of installment, allocation,
/// payment and settings reads (<see cref="SponsorshipReadModel"/>) - never one query per sponsorship. CSV-1 (A-2): the
/// page also carries <see cref="SponsorshipListTotals"/> over that whole filtered set (before paging), summed from the same
/// per-row figures - no extra query.</summary>
internal sealed class GetSponsorshipsHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    ISponsorshipNeedDirectory needs, ICurrentUser currentUser)
    : IQueryHandler<GetSponsorshipsQuery, SponsorshipPage>
{
    public async Task<Result<SponsorshipPage>> HandleAsync(GetSponsorshipsQuery query, CancellationToken ct = default)
    {
        SponsorshipStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out SponsorshipStatus st) ? st : null;
        List<Sponsorship> rows = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            .Where(s => status == null || s.Status == status)
            .Where(s => query.SponsorId == null || s.SponsorSupplierId == query.SponsorId)
            .Where(s => query.FamilyId == null || s.FamilyId == query.FamilyId)
            .Where(s => query.BeneficiaryId == null || s.BeneficiaryId == query.BeneficiaryId) // FAM-A3
            .Where(s => query.Model == null || (int)s.Model == query.Model) // SPM (S2): ?model=1 lists the legacy rows
            .Where(s => query.FundId == null || s.FundId == query.FundId) // RVF: the header fund (narrows inside the scope)
            .OrderByDescending(s => s.CreatedAtUtc).ThenBy(s => s.Id)
            .ToListAsync(ct);

        IReadOnlyList<SponsorshipSummary> summaries = await SponsorshipReadModel.SummariesAsync(
            db, fundContext, rows, OrganizationCalendar.Today(timeProvider), suppliers, beneficiaries, ct, needs,
            SponsorMonth.SponsorMonthAccess.Health(currentUser));
        List<SponsorshipSummary> filtered = [.. summaries.Where(x => !query.OverdueOnly || x.Totals.OverdueCount > 0)];
        var totals = new SponsorshipListTotals(
            filtered.Count,
            filtered.Count(x => x.Status == nameof(SponsorshipStatus.Active)),
            filtered.Sum(x => x.Totals.Received),
            filtered.Sum(x => x.Totals.Remaining),
            filtered.Sum(x => x.Totals.Overdue),
            filtered.Count(x => x.Totals.OverdueCount > 0));
        return Result.Success(new SponsorshipPage(
            [.. filtered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)], filtered.Count, query.Page, query.PageSize, totals));
    }
}

/// <summary>Finance.Sponsorships.View (FR-36). A beneficiary's sponsorships, in scope.</summary>
internal sealed class GetBeneficiarySponsorshipsHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    ISponsorshipNeedDirectory needs, ICurrentUser currentUser)
    : IQueryHandler<GetBeneficiarySponsorshipsQuery, IReadOnlyList<SponsorshipSummary>>
{
    public async Task<Result<IReadOnlyList<SponsorshipSummary>>> HandleAsync(GetBeneficiarySponsorshipsQuery query, CancellationToken ct = default)
    {
        List<Sponsorship> rows = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            .Where(s => s.FamilyId == query.FamilyId).OrderBy(s => s.StartDate).ThenBy(s => s.Id).ToListAsync(ct);
        return Result.Success(await SponsorshipReadModel.SummariesAsync(db, fundContext, rows, OrganizationCalendar.Today(timeProvider), suppliers, beneficiaries, ct,
            needs, SponsorMonth.SponsorMonthAccess.Health(currentUser)));
    }
}

/// <summary>Finance.Sponsorships.View. A sponsor's sponsorships, in scope.</summary>
internal sealed class GetSponsorSponsorshipsHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    ISponsorshipNeedDirectory needs, ICurrentUser currentUser)
    : IQueryHandler<GetSponsorSponsorshipsQuery, IReadOnlyList<SponsorshipSummary>>
{
    public async Task<Result<IReadOnlyList<SponsorshipSummary>>> HandleAsync(GetSponsorSponsorshipsQuery query, CancellationToken ct = default)
    {
        List<Sponsorship> rows = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            .Where(s => s.SponsorSupplierId == query.SupplierId).OrderBy(s => s.StartDate).ThenBy(s => s.Id).ToListAsync(ct);
        return Result.Success(await SponsorshipReadModel.SummariesAsync(db, fundContext, rows, OrganizationCalendar.Today(timeProvider), suppliers, beneficiaries, ct,
            needs, SponsorMonth.SponsorMonthAccess.Health(currentUser)));
    }
}

/// <summary>Finance.Sponsorships.View. One sponsorship: the schedule (each installment with its derived payment status and
/// overdue flag by the sponsor's grace days), the payments with how each was allocated, and the totals.</summary>
internal sealed class GetSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    ISponsorshipNeedDirectory needs, ICurrentUser currentUser)
    : IQueryHandler<GetSponsorshipQuery, SponsorshipDetail>
{
    public async Task<Result<SponsorshipDetail>> HandleAsync(GetSponsorshipQuery query, CancellationToken ct = default)
    {
        Sponsorship? s = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (s is null)
        {
            return Result.Failure<SponsorshipDetail>(SponsorshipErrors.NotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SponsorshipSummary summary = (await SponsorshipReadModel.SummariesAsync(db, fundContext, [s], today, suppliers, beneficiaries, ct,
            needs, SponsorMonth.SponsorMonthAccess.Health(currentUser)))[0];
        int grace = await SponsorshipLedger.GraceDaysForAsync(db, s.SponsorSupplierId, ct);

        // RVF (H4): a monthly sponsorship has no schedule; a converted one's old rows are history, never its figures.
        List<SponsorshipInstallment> installments = s.IsMonthly ? [] : await db.SponsorshipInstallments.AsNoTracking()
            .Where(i => i.SponsorshipId == s.Id).OrderBy(i => i.SeqNo).ToListAsync(ct);
        List<FinancialTransaction> payments = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.SponsorshipId == s.Id && t.Type == TransactionType.Income)
            .OrderBy(t => t.Date).ThenBy(t => t.CreatedAtUtc).ToListAsync(ct);
        List<SponsorshipAllocation> live = await db.SponsorshipAllocations.AsNoTracking()
            .Where(a => a.SponsorshipId == s.Id && !a.IsReversed).ToListAsync(ct);
        string fundName = await db.Funds.AsNoTracking().Where(f => f.Id == s.FundId).Select(f => f.NameAr).FirstAsync(ct);
        string categoryName = await db.TransactionCategories.AsNoTracking().Where(c => c.Id == s.CategoryId).Select(c => c.NameAr).FirstAsync(ct);
        List<SponsorshipEvent> events = await db.SponsorshipEvents.AsNoTracking()
            .Where(e => e.SponsorshipId == s.Id).OrderBy(e => e.AtUtc).ThenBy(e => e.Id).ToListAsync(ct);
        Guid[] familyIds = [.. events.SelectMany(e => new[] { e.FromFamilyId, e.ToFamilyId }).Distinct()];
        Dictionary<Guid, string> familyNames = familyIds.Length == 0
            ? [] : (await beneficiaries.GetAsync(familyIds, ct)).ToDictionary(b => b.Id, b => $"{b.FullNameAr} ({b.Number})");

        return Result.Success(new SponsorshipDetail(
            s.Id, s.Number, s.SponsorSupplierId, summary.SponsorNameAr, s.FamilyId, summary.FamilyNameAr,
            s.FundId, fundName, s.CategoryId, categoryName, s.Amount, s.Preset.ToString(), s.IntervalUnit.ToString(), s.IntervalCount,
            s.StartDate, s.EndDate, s.Status.ToString(), s.Purpose, s.Notes, s.SuspendedFrom, s.CancelReason, s.CompleteReason,
            grace, summary.Totals,
            [.. installments.Select(i => new InstallmentItem(
                i.Id, i.SeqNo, i.PeriodStart, i.PeriodEnd, i.DueDate, i.ExpectedAmount, i.PaidAmount, i.State.ToString(),
                SponsorshipTotalsCalculator.PaymentStatus(i), SponsorshipTotalsCalculator.IsOverdue(i, grace, today)))],
            [.. payments.Select(p => new SponsorshipPaymentItem(
                p.Id, p.Number, p.Date, p.Amount, p.Status.ToString(), p.ReversedByTransactionId,
                live.Where(a => a.TransactionId == p.Id && !a.IsCredit).Sum(a => a.Amount),
                live.Where(a => a.TransactionId == p.Id && a.IsCredit).Sum(a => a.Amount)))],
            s.EndDate is null, summary.Member,
            [.. events.Select(e => new SponsorshipHistoryItem(
                e.Kind.ToString(), e.Kind == SponsorshipEventKind.MemberMoved ? "نقل فرد" : "دمج أسرة", e.Outcome.ToString(),
                e.FromFamilyId, familyNames.GetValueOrDefault(e.FromFamilyId, "—"),
                e.ToFamilyId, familyNames.GetValueOrDefault(e.ToFamilyId, "—"), e.BeneficiaryId, e.Note, e.AtUtc))],
            summary.FamilyNumber, summary.Model, summary.MonthlyAmount, summary.StartMonth, summary.EndMonth, summary.NeedLineId,
            summary.NeedCategoryNameAr, summary.ThisMonthStatus, summary.ThisMonthAr));
    }
}

/// <summary>The list row and its totals, in one place, built for a whole set of sponsorships with one read per table.</summary>
internal static class SponsorshipReadModel
{
    public static async Task<IReadOnlyList<SponsorshipSummary>> SummariesAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<Sponsorship> rows, DateOnly today,
        ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, CancellationToken ct,
        ISponsorshipNeedDirectory? needs = null, bool health = false)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        // SPM: the Monthly rows' «هذا الشهر» is their sponsor's status in his own shown month (one set-based load).
        Guid[] monthlySponsors = [.. rows.Where(s => s.IsMonthly).Select(s => s.SponsorSupplierId).Distinct()];
        // S7: read even when the page has no Monthly row (an empty set), so the command count never depends on the rows.
        SponsorMonth.SponsorMonthData? monthData = await SponsorMonth.SponsorMonthData.LoadAsync(db, fundContext, null, null, ct, monthlySponsors);
        Guid[] lineIds = [.. rows.Where(s => s.NeedLineId != null).Select(s => s.NeedLineId!.Value).Distinct()];
        Dictionary<Guid, string> lineNames = needs is null ? []
            : (await needs.GetAsync(lineIds, health, ct)).ToDictionary(l => l.Id, l => l.CategoryNameAr);

        Guid[] ids = [.. rows.Where(s => !s.IsMonthly).Select(s => s.Id)]; // RVF (H4): legacy rows only
        ILookup<Guid, SponsorshipInstallment> installments = (await db.SponsorshipInstallments.AsNoTracking()
            .Where(i => ids.Contains(i.SponsorshipId)).ToListAsync(ct)).ToLookup(i => i.SponsorshipId);
        Dictionary<Guid, decimal> credit = await db.SponsorshipAllocations.AsNoTracking()
            .Where(a => ids.Contains(a.SponsorshipId) && !a.IsReversed && a.InstallmentId == null)
            .GroupBy(a => a.SponsorshipId).Select(g => new { g.Key, Sum = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        Dictionary<Guid, decimal> pending = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.SponsorshipId != null && ids.Contains(t.SponsorshipId.Value) && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval)
            .GroupBy(t => t.SponsorshipId!.Value).Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

        Guid[] sponsorIds = [.. rows.Select(s => s.SponsorSupplierId).Distinct()];
        Dictionary<Guid, SponsorSettings> own = await db.SponsorSettings.AsNoTracking().Where(x => sponsorIds.Contains(x.SupplierId)).ToDictionaryAsync(x => x.SupplierId, ct);
        int defaultGrace = await SponsorshipLedger.GraceDaysForAsync(db, Guid.Empty, ct);
        var sponsorNames = (await suppliers.GetAsync(sponsorIds, ct)).ToDictionary(x => x.Id, x => x.NameAr);
        // FAM-A6: the family's name and BEN_ number come from the same batch.
        var beneficiaryRefs = (await beneficiaries.GetAsync([.. rows.Select(s => s.FamilyId).Distinct()], ct))
            .ToDictionary(x => x.Id);
        // FAM-A3: the named members, in one call; any status (an existing sponsorship keeps its member's name).
        Guid[] memberIds = [.. rows.Select(s => s.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, SponsorshipMemberRef> members = memberIds.Length == 0
            ? []
            : (await beneficiaries.GetBeneficiariesByIdAsync(memberIds, ct))
                .ToDictionary(m => m.Id, m => new SponsorshipMemberRef(m.Id, m.Number, m.FullNameAr, m.RelationAr, m.IsOrphan));

        return [.. rows.Select(s =>
        {
            int grace = own.TryGetValue(s.SponsorSupplierId, out SponsorSettings? o) ? o.GraceDays : defaultGrace;
            SponsorshipFigures f = SponsorshipTotalsCalculator.Compute(
                [.. installments[s.Id]], s.EndDate is null, pending.GetValueOrDefault(s.Id), credit.GetValueOrDefault(s.Id), grace, today);
            return new SponsorshipSummary(
                s.Id, s.Number, s.SponsorSupplierId, sponsorNames.GetValueOrDefault(s.SponsorSupplierId, string.Empty),
                s.FamilyId, beneficiaryRefs.GetValueOrDefault(s.FamilyId)?.FullNameAr ?? string.Empty, s.FundId, s.Amount,
                s.Preset.ToString(), s.IntervalUnit.ToString(), s.IntervalCount, s.StartDate, s.EndDate, s.Status.ToString(),
                new SponsorshipTotals(f.Expected, f.DueToDate, f.Received, f.Pending, f.Remaining, f.Overdue, f.OverdueCount, f.Credit, f.CollectionRate, f.Advance, f.PaidToDate),
                s.EndDate is null, s.BeneficiaryId is Guid m ? members.GetValueOrDefault(m) : null,
                beneficiaryRefs.GetValueOrDefault(s.FamilyId)?.Number ?? string.Empty,
                s.IsMonthly && monthData is not null ? MonthStatus(monthData, s.SponsorSupplierId, today).Status
                    : SponsorshipTotalsCalculator.ThisMonthStatus([.. installments[s.Id]], grace, today),
                (int)s.Model, s.MonthlyAmount, s.StartMonth, s.EndMonth, s.NeedLineId,
                s.NeedLineId is Guid lid ? lineNames.GetValueOrDefault(lid) : null,
                s.IsMonthly && monthData is not null ? MonthStatus(monthData, s.SponsorSupplierId, today).MonthAr : null);
        })];
    }

    private static (string Status, string MonthAr) MonthStatus(SponsorMonth.SponsorMonthData data, Guid sponsor, DateOnly today)
    {
        DateOnly m = data.ShownFor(sponsor, today).Month;
        decimal required = data.Required(sponsor, m);
        return (SponsorMonthRules.Status(required, data.Paid(sponsor, m), m, today, data.Grace(sponsor)), SponsorMonthRules.MonthAr(m));
    }
}
