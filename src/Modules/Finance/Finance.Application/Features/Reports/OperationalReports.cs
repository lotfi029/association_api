using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Application.Features.Accounts;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Endpoints;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Reports;

internal sealed class GetKitchenReportValidator : AbstractValidator<GetKitchenReportQuery>
{
    public GetKitchenReportValidator()
    {
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>
/// Finance.Reports.View - the kitchen report (FR-27) over the Kitchen system fund (404 outside scope). Funding received =
/// the fund's inter-fund transfers in; expenses by category, kitchen and season (one grouped read of the period's Expense
/// rows joined to their documents for the season); the automatic drafts still Draft/Pending and the documents needing
/// review; the fund's balance at To. With no kitchen/season filter, the expense total equals the Kitchen-fund statement's.
/// </summary>
internal sealed class GetKitchenReportHandler(
    FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetKitchenReportQuery, KitchenReport>
{
    public async Task<Result<KitchenReport>> HandleAsync(GetKitchenReportQuery query, CancellationToken ct = default)
    {
        // PNK D14: the named fund (a production line's fund), else the system Kitchen fund.
        Fund? fund = query.FundId is { } fundId
            ? await db.Funds.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fundId, ct)
            : await db.Funds.AsNoTracking().FirstOrDefaultAsync(f => f.IsSystem && f.Kind == FundKind.Kitchen, ct);
        if (fund is null || (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fund.Id, ct)).IsFailure)
        {
            return Result.Failure<KitchenReport>(FinanceErrors.FundNotFound);
        }

        IQueryable<MoneyLedgerEntry> ledger = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.FundId == fund.Id);
        decimal funding = await (
                from e in ledger
                where e.EntryType == LedgerEntryType.TransferIn && e.Date >= query.From && e.Date <= query.To
                join t in db.FinancialTransactions on e.TransactionId equals t.Id
                where t.IsInterFund
                select e.Amount)
            .SumAsync(a => (decimal?)a, ct) ?? 0m;

        var expenses = await (
                from e in ledger
                where e.EntryType == LedgerEntryType.Expense && e.Date >= query.From && e.Date <= query.To
                group e by e.CategoryId into g
                select new { CategoryId = g.Key, Amount = -g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        // RV5 (FIN-F4): reversals in the period, attributed through their ORIGINAL document (its type):
        // a reversed kitchen expense comes back as ReversalIn, reversed funding goes out as ReversalOut. Before, the report
        // showed a reversed 5,000 expense as spent and nothing said it had been undone.
        var reversals = await (
                from e in ledger
                where (e.EntryType == LedgerEntryType.ReversalIn || e.EntryType == LedgerEntryType.ReversalOut) && e.Date >= query.From && e.Date <= query.To
                join r in db.FinancialTransactions on e.TransactionId equals r.Id
                join o in db.FinancialTransactions on r.ReversesTransactionId equals o.Id
                select new { e.Amount, o.Type, o.IsInterFund })
            .ToListAsync(ct);
        decimal expenseReversed = reversals.Where(x => x.Type == TransactionType.Expense).Sum(x => x.Amount);
        decimal fundingReversed = -reversals.Where(x => x.Type == TransactionType.Transfer && x.IsInterFund).Sum(x => x.Amount);

        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.FundId == fund.Id);
        var drafts = await docs.Where(t => t.IsSystemGenerated && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval))
            .GroupBy(_ => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(t => t.Amount) }).FirstOrDefaultAsync(ct);
        int review = await docs.CountAsync(t => t.NeedsReview && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
        decimal balance = await ledger.Where(e => e.Date <= query.To).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        Dictionary<Guid, string> categories = await LedgerMath.CategoryNamesAsync(db, ct);

        return Result.Success(new KitchenReport(
            fund.Id, query.From, query.To, funding, expenses.Sum(x => x.Amount),
            [.. expenses.GroupBy(x => x.CategoryId).Select(g => new CategoryAmount(g.Key, g.Key is Guid c ? categories.GetValueOrDefault(c) : null, g.Sum(x => x.Amount)))
                .OrderByDescending(x => x.Amount).ThenBy(x => x.CategoryNameAr)],
            drafts?.Count ?? 0, drafts?.Amount ?? 0m, review, balance, expenseReversed, fundingReversed));
    }
}

internal sealed class GetRegisterValidator : AbstractValidator<GetRegisterQuery>
{
    private static readonly string[] SortKeys =
    [
        "name", "status", "date", "amount", "fund", "account", "category", "system", "review", "created", "submitted", "approved", "rejected", "cancelled",
    ];

    public GetRegisterValidator()
    {
        RuleFor(q => q.Type).Must(t => t is null || EnumInput.TryParseDefined(t, out TransactionType _)).WithMessage("نوع الحركة غير معروف.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionStatus _)).WithMessage("حالة الحركة غير معروفة.");
        RuleFor(q => q.Source).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionSource _)).WithMessage("مصدر الحركة غير معروف.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000).WithMessage("رقم الصفحة غير صالح.");
        RuleFor(q => q).Must(q => q.PageSize >= 1 && q.PageSize <= (q.Export ? 5000 : 200))
            .WithName("PageSize").WithMessage("حجم الصفحة يجب أن يكون بين 1 و200 (حتى 5000 عند التصدير).");
        this.ApplySortRules(q => q.Sort, SortKeys);
    }
}

/// <summary>Finance.Reports.View - the register (plan §5): every document in any status, in scope, newest first or by a
/// column title, with the names of who created, submitted, approved, rejected or cancelled it (one employee-directory batch
/// per page). Those five columns sort by their time (the owner's decision): the names are HR's, not in this database
/// query.</summary>
internal sealed class GetRegisterHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees) : IQueryHandler<GetRegisterQuery, RegisterPage>
{
    public async Task<Result<RegisterPage>> HandleAsync(GetRegisterQuery query, CancellationToken ct = default)
    {
        TransactionType? type = query.Type is not null && EnumInput.TryParseDefined(query.Type, out TransactionType tt) ? tt : null;
        TransactionStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransactionStatus ts) ? ts : null;
        TransactionSource? source = query.Source is not null && EnumInput.TryParseDefined(query.Source, out TransactionSource ms) ? ms : null;
        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => (query.From == null || t.Date >= query.From) && (query.To == null || t.Date <= query.To))
            .Where(t => (type == null || t.Type == type) && (status == null || t.Status == status) && (source == null || t.Source == source))
            .Where(t => query.FundId == null || t.FundId == query.FundId || t.ToFundId == query.FundId)
            .Where(t => query.AccountId == null || t.AccountId == query.AccountId || t.FromAccountId == query.AccountId || t.ToAccountId == query.AccountId)
            .Where(t => query.CategoryId == null || t.CategoryId == query.CategoryId);
        int total = await docs.CountAsync(ct);
        var sort = ReportSort.Parse(query.Sort);
        bool down = sort is { Descending: true };
        IOrderedQueryable<FinancialTransaction>? sorted = sort?.Key switch
        {
            "name" => docs.OrderByWord<FinancialTransaction, TransactionType>(t => t.Type, Word, down),
            "status" => docs.OrderByWord<FinancialTransaction, TransactionStatus>(t => t.Status, Word, down),
            "date" => docs.OrderBySort(t => t.Date, down),
            "amount" => docs.OrderBySort(t => t.Amount, down),
            "fund" => await docs.OrderByNameAsync(
                t => t.FundId, db.Funds.Where(f => docs.Select(t => t.FundId).Contains(f.Id)).Select(f => new SortName(f.Id, f.NameAr)), down, ct),
            "account" => await docs.OrderByNameAsync(
                t => t.AccountId ?? t.FromAccountId,
                db.FinancialAccounts.Where(a => docs.Select(t => t.AccountId ?? t.FromAccountId).Contains(a.Id)).Select(a => new SortName(a.Id, a.NameAr)), down, ct),
            "category" => await docs.OrderByNameAsync(
                t => t.CategoryId, db.TransactionCategories.Where(c => docs.Select(t => t.CategoryId).Contains(c.Id)).Select(c => new SortName(c.Id, c.NameAr)), down, ct),
            // «نعم» or «—»: the one value comes first and the missing one last, in both directions.
            "system" => docs.OrderByDescending(t => t.IsSystemGenerated),
            "review" => docs.OrderByDescending(t => t.NeedsReview),
            "created" => docs.OrderBySort(t => t.CreatedAtUtc, down),
            "submitted" => docs.OrderBySort(t => t.SubmittedAtUtc, down),
            "approved" => docs.OrderBySort(t => t.ApprovedAtUtc, down),
            "rejected" => docs.OrderBySort(t => t.RejectedAtUtc, down),
            "cancelled" => docs.OrderBySort(t => t.CancelledAtUtc, down),
            _ => null,
        };
        var page = await (sorted?.ThenByDescending(t => t.Date) ?? docs.OrderByDescending(t => t.Date)).ThenByDescending(t => t.Number)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(t => new
            {
                t,
                Fund = db.Funds.Where(f => f.Id == t.FundId).Select(f => f.NameAr).FirstOrDefault(),
                Account = db.FinancialAccounts.Where(a => a.Id == (t.AccountId ?? t.FromAccountId)).Select(a => a.NameAr).FirstOrDefault(),
                Category = db.TransactionCategories.Where(c => c.Id == t.CategoryId).Select(c => c.NameAr).FirstOrDefault(),
            })
            .ToListAsync(ct);

        Guid[] people = [.. page.SelectMany(x => new[] { x.t.CreatedBy, x.t.SubmittedBy, x.t.ApprovedBy, x.t.RejectedBy, x.t.CancelledBy })
            .Where(id => id is not null).Select(id => id!.Value).Distinct()];
        Dictionary<Guid, string> names = people.Length == 0 ? [] : (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        string? Name(Guid? id) => id is Guid g ? names.GetValueOrDefault(g) : null;

        return Result.Success(new RegisterPage(
            [.. page.Select(x => new RegisterRow(
                x.t.Id, x.t.Number, x.t.Type.ToString(), x.t.Status.ToString(), x.t.Date, x.t.Amount, x.Fund ?? string.Empty, x.Account, x.Category,
                x.t.IsSystemGenerated, x.t.NeedsReview, Name(x.t.CreatedBy), x.t.CreatedAtUtc, Name(x.t.SubmittedBy), x.t.SubmittedAtUtc,
                Name(x.t.ApprovedBy), x.t.ApprovedAtUtc, Name(x.t.RejectedBy), x.t.RejectedAtUtc, Name(x.t.CancelledBy), x.t.CancelledAtUtc,
                x.t.Source.ToString()))],
            total, query.Page, query.PageSize));
    }

    /// <summary>The word the CSV and the web show for a type or a status.</summary>
    private static string Word<TEnum>(TEnum value)
        where TEnum : struct, Enum => FinanceEnumLabels.Ar<TEnum>(value.ToString())!;
}

/// <summary>Finance.Dashboard.View - plan §5: balances per fund (cash vs bank, the live <c>Balance</c>), pending approvals,
/// system drafts still awaiting an account, documents needing
/// review, and active accounts not reconciled for more than 30 days (last approved as-of date, else the opening date).</summary>
internal sealed class GetFinanceDashboardHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetFinanceDashboardQuery, FinanceDashboard>
{
    public async Task<Result<FinanceDashboard>> HandleAsync(GetFinanceDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Select(a => new
            {
                a.Id,
                a.Number,
                a.NameAr,
                a.Type,
                a.IsActive,
                a.FundId,
                a.Balance,
                a.OpeningDate,
            })
            .OrderBy(a => a.Type).ThenBy(a => a.Number)
            .ToListAsync(ct);
        // FRD-A3: the one «last reconciled» rule, shared with the accounts list and window.
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, fundContext, [.. accounts.Select(a => a.Id)], ct);
        DateOnly? LastReconciled(Guid id) => reconciled.TryGetValue(id, out DateOnly asOf) ? asOf : null;
        Guid[] fundIds = [.. accounts.Select(a => a.FundId).Distinct()];
        List<Fund> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).OrderBy(f => f.Kind).ThenBy(f => f.Code).ToListAsync(ct);
        List<FundBalance> byFund = [.. funds.Select(f =>
        {
            var own = accounts.Where(a => a.FundId == f.Id).ToList();
            decimal cash = own.Where(a => a.Type == AccountType.Cash).Sum(a => a.Balance);
            decimal bank = own.Where(a => a.Type == AccountType.Bank).Sum(a => a.Balance);
            return new FundBalance(f.Id, f.NameAr, f.Kind.ToString(), cash, bank, cash + bank,
                [.. own.Select(a => new AccountBalance(a.Id, a.Number, a.NameAr, a.Type.ToString(), a.IsActive, a.Balance))]);
        })];

        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext);
        var counts = await docs
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Pending = g.Count(t => t.Status == TransactionStatus.PendingApproval),
                PendingAmount = g.Where(t => t.Status == TransactionStatus.PendingApproval).Sum(t => (decimal?)t.Amount) ?? 0m,
                Drafts = g.Count(t => t.IsSystemGenerated && t.Status == TransactionStatus.Draft && t.AccountId == null && t.Type == TransactionType.Expense),
                DraftsAmount = g.Where(t => t.IsSystemGenerated && t.Status == TransactionStatus.Draft && t.AccountId == null && t.Type == TransactionType.Expense)
                    .Sum(t => (decimal?)t.Amount) ?? 0m,
                Review = g.Count(t => t.NeedsReview && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled),
            })
            .FirstOrDefaultAsync(ct);
        DateOnly staleBefore = today.AddDays(-30);

        return Result.Success(new FinanceDashboard(
            byFund, byFund.Sum(f => f.Cash), byFund.Sum(f => f.Bank), counts?.Pending ?? 0, counts?.PendingAmount ?? 0m,
            counts?.Drafts ?? 0, counts?.DraftsAmount ?? 0m,
            counts?.Review ?? 0,
            [.. accounts.Where(a => a.IsActive && (LastReconciled(a.Id) ?? a.OpeningDate) < staleBefore)
                .Select(a => new StaleAccount(a.Id, a.Number, a.NameAr, a.Type.ToString(), LastReconciled(a.Id)))]));
    }
}
