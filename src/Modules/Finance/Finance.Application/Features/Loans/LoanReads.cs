using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Contacts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using SharedKernel;

namespace Finance.Application.Features.Loans;

/// <summary>A loan row with its joined names, its schedule and its computed figures.</summary>
internal sealed record LoanRead(LoanListItem Item, Loan Loan, IReadOnlyList<LoanScheduleRow> Rows, LoanFigures Figures);

/// <summary>
/// Rev. 2 §3.7: the one set-based load behind every loan read - the list, the detail, the borrower, the dashboard and the
/// position. Three commands whatever the row count: the loans with their names, their installments, and this month's
/// approved collections. The figures are <see cref="LoanMath.Compute"/>'s, with today and the grace days of now (D-R2-11).
/// </summary>
internal static class LoanReadModel
{
    public static async Task<IReadOnlyList<LoanRead>> LoadAsync(FinanceDbContext db, IFundContext fundContext, IQueryable<Loan> loans, DateOnly today, int graceDays, CancellationToken ct)
    {
        var rows = await loans.ApplyFundScope(fundContext).AsNoTracking()
            .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => new { l, b })
            .Join(db.LoanCenters, x => x.b.CenterId, c => c.Id, (x, c) => new { x.l, x.b, Center = c.NameAr })
            .Join(db.LoanVillages, x => x.b.VillageId, v => v.Id, (x, v) => new { x.l, x.b, x.Center, Village = v.NameAr })
            .Join(db.LoanProjects, x => x.l.ProjectId, p => p.Id, (x, p) => new { x.l, x.b, x.Center, x.Village, Project = p.NameAr })
            .Join(db.LoanProducts, x => x.l.ProductId, p => p.Id, (x, p) => new { x.l, x.b, x.Center, x.Village, x.Project, Product = p.NameAr })
            .OrderBy(x => x.l.Number)
            .ToListAsync(ct);

        Guid[] ids = [.. rows.Select(r => r.l.Id)];
        ILookup<Guid, LoanScheduleRow> installments = (await db.LoanInstallments.AsNoTracking().ApplyFundScope(db, fundContext)
                .Where(i => ids.Contains(i.LoanId))
                .Select(i => new { i.LoanId, i.SeqNo, i.DueDate, i.Amount, i.PaidAmount })
                .ToListAsync(ct))
            .ToLookup(i => i.LoanId, i => new LoanScheduleRow(i.SeqNo, i.DueDate, i.Amount, i.PaidAmount));

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        Dictionary<Guid, decimal> paidThisMonth = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId != null && ids.Contains(t.LoanId.Value) && t.Type == TransactionType.Income
                && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null && t.Date >= monthStart && t.Date <= today)
            .GroupBy(t => t.LoanId!.Value)
            .Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

        return [.. rows.Select(r =>
        {
            // A reversed payout keeps its installment rows (LoanLedger.CancelPayout), but a Cancelled loan owes nothing: it
            // reads with no schedule, so no installment of it is ever «متأخر».
            IReadOnlyList<LoanScheduleRow> schedule = r.l.Status == LoanStatus.Cancelled ? [] : [.. installments[r.l.Id]];
            LoanFigures figures = LoanMath.Compute(
                Terms(r.l), schedule, paidThisMonth.GetValueOrDefault(r.l.Id), today, graceDays);
            var item = new LoanListItem(
                r.l.Id, r.l.Number, r.b.Id, r.b.FullName, r.b.NationalId, r.b.Phone, r.b.CenterId, r.Center, r.b.VillageId, r.Village,
                r.l.ProjectId, r.Project, r.l.ProductId, r.Product, r.l.Amount, r.l.DiscountRate, r.l.DiscountAmount, r.l.NetDue,
                r.l.InstallmentCount, r.l.InstallmentAmount, r.l.LastInstallmentAmount, r.l.RegistrationDate, r.l.ExecutionDateOverride,
                r.l.ExecutionDate, r.l.Status.ToString(), r.l.IsConcurrent, r.l.WrittenOffAmount, r.l.GuarantorName, r.l.GuarantorNationalId,
                r.l.GuarantorPhone, r.l.PayoutTransactionId, ToDto(figures), r.l.IsOpeningBalance, r.l.OpeningAsOfDate,
                r.l.CreatedBy, r.l.CreatedAtUtc);
            return new LoanRead(item, r.l, schedule, figures);
        })];
    }

    public static LoanTermsInput Terms(Loan l) =>
        new(l.NetDue, l.InstallmentCount, l.InstallmentAmount, l.LastInstallmentAmount, l.ExecutionDate, l.Status, l.CollectedAmount, l.WrittenOffAmount);

    public static LoanFiguresDto ToDto(LoanFigures f) =>
        new(f.Collected, f.Remaining, f.PaidCount, f.RemainingCount, f.PaymentRatio, f.DueToDate, f.Late, f.RequiredThisMonth,
            f.AmountThisMonth, f.PaidThisMonth, f.FirstUnpaid, f.LastInstallmentDate, f.DisplayStatus.ToString());

    public static async Task<(DateOnly Today, int Grace)> ClockAsync(FinanceDbContext db, TimeProvider timeProvider, CancellationToken ct) =>
        (OrganizationCalendar.Today(timeProvider), await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.LoansLateGraceDays, 5, ct));
}

internal sealed class GetLoansValidator : AbstractValidator<GetLoansQuery>
{
    public GetLoansValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out LoanDisplayStatus _))
            .WithMessage("الحالة يجب أن تكون NotStarted أو Regular أو Late أو Paid أو WrittenOff أو Cancelled.");
        RuleFor(q => q.Lifecycle).Must(s => s is null || EnumInput.TryParseDefined(s, out LoanStatus _))
            .WithMessage("حالة القرض غير معروفة.");
    }
}

/// <summary>Finance.Loans.View. SR-5.8: every sheet column, filtered by center, village, project, product, borrower and
/// stored status in SQL, then by the computed sheet status, then paged (0-based) in memory.</summary>
internal sealed class GetLoansHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ICurrentUser currentUser, INotificationDays notificationDays)
    : IQueryHandler<GetLoansQuery, IReadOnlyList<LoanListItem>>
{
    public async Task<Result<IReadOnlyList<LoanListItem>>> HandleAsync(GetLoansQuery query, CancellationToken ct = default)
    {
        LoanStatus? lifecycle = query.Lifecycle is not null && EnumInput.TryParseDefined(query.Lifecycle, out LoanStatus ls) ? ls : null;
        string? pattern = LikePattern.Contains(query.Search);
        IQueryable<Loan> loans = db.Loans.ApplyFundScope(fundContext)
            .WhereCreatedByMe(query.CreatedByMe, currentUser, l => l.CreatedBy)
            .Where(l => query.ProjectId == null || l.ProjectId == query.ProjectId)
            .Where(l => query.ProductId == null || l.ProductId == query.ProductId)
            .Where(l => query.BorrowerId == null || l.BorrowerId == query.BorrowerId)
            .Where(l => lifecycle == null || l.Status == lifecycle)
            .Where(l => db.Borrowers.Any(b => b.Id == l.BorrowerId
                && (query.CenterId == null || b.CenterId == query.CenterId)
                && (query.VillageId == null || b.VillageId == query.VillageId)
                && (pattern == null
                    || EF.Functions.ILike(b.FullName, pattern, LikePattern.EscapeChar)
                    || EF.Functions.ILike(b.NationalId, pattern, LikePattern.EscapeChar)
                    || b.Phone != null && EF.Functions.ILike(b.Phone, pattern, LikePattern.EscapeChar)
                    || EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar))));

        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        IReadOnlyList<LoanRead> read = await LoanReadModel.LoadAsync(db, fundContext, loans, today, grace, ct);
        int soonDays = await notificationDays.GetAsync(FinanceKinds.Installment, ct);
        bool DueSoon(LoanRead r) => r.Figures.Late == 0 && LoanMath.DueNow(r.Loan.Status, r.Figures, r.Rows, today, soonDays).Count > 0;
        List<LoanListItem> items = [.. read.Where(r => query.Status is null || r.Figures.DisplayStatus.ToString() == query.Status)
            .Select(r => r.Item with { Figures = r.Item.Figures with { DueSoon = DueSoon(r) } })];
        return Result.Success<IReadOnlyList<LoanListItem>>(query.Export ? items : items.ToPagedList(query.Page, query.PageSize));
    }
}

/// <summary>Finance.Loans.View. SR-5.15: the loan's sheet row, the full schedule with each installment's state, the
/// payments in collection order with their check, the contacts and the write-offs.</summary>
internal sealed class GetLoanHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IEmployeeDirectory employees)
    : IQueryHandler<GetLoanQuery, LoanDetail>
{
    public async Task<Result<LoanDetail>> HandleAsync(GetLoanQuery query, CancellationToken ct = default)
    {
        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        IReadOnlyList<LoanRead> read = await LoanReadModel.LoadAsync(db, fundContext, db.Loans.ApplyFundScope(fundContext).Where(l => l.Id == query.Id), today, grace, ct);
        if (read.Count == 0)
        {
            return Result.Failure<LoanDetail>(LoanErrors.NotFound);
        }

        LoanRead r = read[0];
        DateOnly graceDate = today.AddDays(-grace);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        List<LoanInstallmentItem> schedule = [.. r.Rows.Select(i => new LoanInstallmentItem(i.SeqNo, i.DueDate, i.Amount, i.PaidAmount,
            i.PaidAmount == i.Amount ? "Paid"
            : i.DueDate < graceDate ? "Late"
            : i.PaidAmount > 0 ? "Partial"
            : i.DueDate < monthStart.AddMonths(1) ? "Due"
            : "Upcoming"))];

        var docs = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId == query.Id && t.Type == TransactionType.Income)
            .OrderBy(t => t.Date).ThenBy(t => t.CreatedAtUtc).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Number, t.Date, t.Amount, t.Status, t.ReversedByTransactionId, t.NeedsReview, t.NeedsReviewReason, t.Notes })
            .ToListAsync(ct);
        // R2-FIX-1 (B6): live allocations only - where each collection lies now (after any re-pack), and the opening part.
        var live = await db.LoanAllocations.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(a => a.LoanId == query.Id && !a.IsReversed)
            .Join(db.LoanInstallments, a => a.InstallmentId, i => i.Id, (a, i) => new { a.TransactionId, a.IsOpening, a.Amount, i.SeqNo })
            .ToListAsync(ct);
        var firstInstallment = live.Where(a => a.TransactionId is not null)
            .GroupBy(a => a.TransactionId!.Value).ToDictionary(g => g.Key, g => g.Min(a => a.SeqNo));
        decimal openingCollected = live.Where(a => a.IsOpening).Sum(a => a.Amount);

        int index = 0;
        List<LoanPaymentItem> payments = [.. docs.Select(d =>
        {
            index++;
            decimal scheduled = r.Loan.InstallmentAmount;
            bool differs = d.NeedsReviewReason?.Contains(LoanCollectionRules.ReviewReason, StringComparison.Ordinal) == true;
            return new LoanPaymentItem(index, d.Id, d.Number, d.Date, d.Amount, scheduled, d.Status.ToString(), d.ReversedByTransactionId is not null,
                d.NeedsReview, d.Notes, differs ? "AmountDiffers" : "Ok", firstInstallment.TryGetValue(d.Id, out int no) ? no : null);
        })];

        IReadOnlyList<LoanContactItem> contacts = await LoanContactReads.ListAsync(db, fundContext, employees, query.Id, ct);
        IReadOnlyList<LoanWriteOffItem> writeOffs = await LoanWriteOffReads.ListAsync(db, fundContext, employees, query.Id, ct);
        var payout = r.Loan.PayoutTransactionId is Guid pid
            ? await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).Where(t => t.Id == pid)
                .Select(t => new { t.Number, t.Date, t.AccountId, AccountNameAr = db.FinancialAccounts.Where(a => a.Id == t.AccountId).Select(a => a.NameAr).FirstOrDefault() })
                .FirstOrDefaultAsync(ct)
            : null;
        string? openingLine = r.Loan.IsOpeningBalance && r.Loan.OpeningAsOfDate is DateOnly asOf
            ? $"محصّل قبل البدء — {openingCollected.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} حتى {asOf.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}"
            : null;
        return Result.Success(new LoanDetail(
            r.Item, payout?.Number, r.Loan.CancelReason, r.Loan.Notes, schedule, payments, contacts, writeOffs,
            r.Loan.IsOpeningBalance ? openingCollected : 0m, r.Loan.OpeningAsOfDate, openingLine,
            payout?.AccountId, payout?.AccountNameAr, payout?.Date));
    }
}

/// <summary>Finance.Loans.View. A borrower with all their loans (in the caller's funds); «بدون تمويل» (<c>NoFunding</c>)
/// when there is none.</summary>
internal sealed class GetBorrowerHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : IQueryHandler<GetBorrowerQuery, BorrowerDetail>
{
    public async Task<Result<BorrowerDetail>> HandleAsync(GetBorrowerQuery query, CancellationToken ct = default)
    {
        List<BorrowerItem> found = await BorrowerReads.Query(db, fundContext, db.Borrowers.Where(b => b.Id == query.Id)).ToListAsync(ct);
        if (found.Count == 0)
        {
            return Result.Failure<BorrowerDetail>(LoanErrors.BorrowerNotFound);
        }

        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        IReadOnlyList<LoanRead> loans = await LoanReadModel.LoadAsync(db, fundContext, db.Loans.ApplyFundScope(fundContext).Where(l => l.BorrowerId == query.Id), today, grace, ct);
        LoanRead? latest = loans.Where(l => l.Loan.Status != LoanStatus.Cancelled).OrderByDescending(l => l.Loan.RegistrationDate).ThenByDescending(l => l.Loan.Number).FirstOrDefault();
        return Result.Success(new BorrowerDetail(found[0], latest?.Figures.DisplayStatus.ToString() ?? "NoFunding", [.. loans.Select(l => l.Item)]));
    }
}

internal static class LoanContactReads
{
    public static async Task<IReadOnlyList<LoanContactItem>> ListAsync(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, Guid loanId, CancellationToken ct)
    {
        List<ContactLog> rows = await db.ContactLog.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(c => c.LoanId == loanId)
            .OrderByDescending(c => c.ContactedAtUtc).ThenBy(c => c.Id)
            .ToListAsync(ct);
        var names = (await employees.GetAsync([.. rows.Select(r => r.ContactedBy).Distinct()], ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        return [.. rows.Select(c => new LoanContactItem(
            c.Id, c.Reason.ToString(), c.Outcome.ToString(), c.FollowUpOn, c.Note, c.ContactedBy, names.GetValueOrDefault(c.ContactedBy, ""), c.ContactedAtUtc))];
    }
}
