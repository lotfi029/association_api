using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Reports;

/// <summary>The ledger reads every F8 report shares - one SQL command each, never one per row (the C10 rule). A fund's
/// figures read <c>fin.MoneyLedger</c> through <c>ApplyFundScope</c>; an account's own figures (its statement, its movement)
/// read all of it once the account is in scope. The ledger holds Approved money only, so no report needs a status filter.</summary>
internal static class LedgerMath
{
    /// <summary>Per account: opening (Σ before <paramref name="from"/>), in and out (Σ positive / Σ negative rows in the
    /// period), closing (Σ on or before <paramref name="to"/>) and the period's row count - one command with correlated
    /// sums. <paramref name="ledger"/>: the rows that count, the caller's choice.</summary>
    public static async Task<List<AccountMovement>> MovementsAsync(
        IQueryable<MoneyLedgerEntry> ledger, IQueryable<FinancialAccount> accounts, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await accounts
            .Select(a => new
            {
                a.Id,
                a.Number,
                a.NameAr,
                a.Type,
                Opening = ledger.Where(e => e.AccountId == a.Id && e.Date < from).Sum(e => (decimal?)e.Amount) ?? 0m,
                In = ledger.Where(e => e.AccountId == a.Id && e.Date >= from && e.Date <= to && e.Amount > 0).Sum(e => (decimal?)e.Amount) ?? 0m,
                Out = ledger.Where(e => e.AccountId == a.Id && e.Date >= from && e.Date <= to && e.Amount < 0).Sum(e => (decimal?)e.Amount) ?? 0m,
                Closing = ledger.Where(e => e.AccountId == a.Id && e.Date <= to).Sum(e => (decimal?)e.Amount) ?? 0m,
                Rows = ledger.Count(e => e.AccountId == a.Id && e.Date >= from && e.Date <= to),
            })
            .OrderBy(x => x.Type).ThenBy(x => x.Number)
            .ToListAsync(ct);
        return [.. rows.Select(x => new AccountMovement(x.Id, x.Number, x.NameAr, x.Type.ToString(), null, x.Opening, x.In, -x.Out, x.Closing, x.Rows))];
    }

    /// <summary><see cref="MovementsAsync"/> of ONE fund with the pockets inside it: per account, that fund's part of it - so the lines add up to the
    /// fund's figures - over the accounts it has a movement on (<see cref="FundBalances.AccountsOf"/>). Each line's
    /// <c>FundId</c> is the fund asked for. A fund outside the caller's scope gives no line.</summary>
    public static async Task<List<AccountMovement>> FundMovementsAsync(
        FinanceDbContext db, IFundContext fundContext, Guid fundId, AccountType? type, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Guid[] own = await FundPockets.WithAsync(db, fundId, ct);
        IQueryable<MoneyLedgerEntry> ledger = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => own.Contains(e.FundId));
        List<AccountMovement> rows = await MovementsAsync(
            ledger, FundBalances.AccountsOf(db, ledger).Where(a => type == null || a.Type == type), from, to, ct);
        return [.. rows.Select(r => r with { FundId = fundId })];
    }

    /// <summary>The funds with those ids, and the fund a pocket among them is inside - except in a report on one pocket.</summary>
    public static IQueryable<Fund> FundsOf(FinanceDbContext db, Guid[] fundIds, Guid? asked) =>
        db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)
            || (asked == null || asked == f.Id) && db.Funds.Any(p => p.ParentFundId == f.Id && fundIds.Contains(p.Id)));

    /// <summary>Every fund of <paramref name="parts"/> with its balance: cash, bank and its part of each account (<see cref="FundTree"/>). A
    /// fund without a movement is not listed. <paramref name="asked"/>: the one fund the report is on.</summary>
    public static async Task<List<FundBalance>> ByFundAsync(
        FinanceDbContext db, IReadOnlyList<FundAccountPart> parts, Guid? asked, CancellationToken ct)
    {
        Guid[] fundIds = [.. parts.Select(p => p.FundId).Distinct()];
        List<FundLine> funds = await FundTree.ListAsync(FundsOf(db, fundIds, asked).OrderBy(f => f.Kind).ThenBy(f => f.Code), ct);
        return [.. funds.Select(f =>
        {
            // GroupBy keeps the order (account type, then number).
            var own = parts.Where(p => f.With.Contains(p.FundId)).GroupBy(p => p.Account.Id)
                .Select(g => (g.First().Account, Amount: g.Sum(p => p.Amount))).OrderBy(p => p.Account.Type).ThenBy(p => p.Account.Number, StringComparer.Ordinal).ToList();
            decimal cash = own.Where(p => p.Account.Type == AccountType.Cash).Sum(p => p.Amount);
            decimal bank = own.Where(p => p.Account.Type == AccountType.Bank).Sum(p => p.Amount);
            return new FundBalance(f.Id, f.NameAr, f.Kind.ToString(), cash, bank, cash + bank,
                [.. own.Select(p => new AccountBalance(p.Account.Id, p.Account.Number, p.Account.NameAr, p.Account.Type.ToString(), p.Account.IsActive, p.Amount))],
                f.ParentId);
        })];
    }

    public static async Task<Dictionary<Guid, string>> CategoryNamesAsync(FinanceDbContext db, CancellationToken ct) =>
        await db.TransactionCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
}

internal sealed class GetFundStatementValidator : AbstractValidator<GetFundStatementQuery>
{
    public GetFundStatementValidator()
    {
        RuleFor(q => q.FundId).NotEmpty().WithMessage("الصندوق مطلوب.");
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>Finance.Reports.View - the fund statement (plan §5). Three commands: the fund, the per-account movements
/// (<see cref="LedgerMath.FundMovementsAsync"/>) and the period's ledger rows grouped by entry type, category and "inter-fund".</summary>
internal sealed class GetFundStatementHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetFundStatementQuery, FundStatement>
{
    public async Task<Result<FundStatement>> HandleAsync(GetFundStatementQuery query, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.AsNoTracking().FirstOrDefaultAsync(f => f.Id == query.FundId, ct);
        if (fund is null || (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fund.Id, ct)).IsFailure)
        {
            return Result.Failure<FundStatement>(FinanceErrors.FundNotFound);
        }

        List<AccountMovement> accounts = await LedgerMath.FundMovementsAsync(db, fundContext, fund.Id, null, query.From, query.To, ct);

        Guid[] own = await FundPockets.WithAsync(db, fund.Id, ct);
        var groups = await (
                from e in db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
                where own.Contains(e.FundId) && e.Date >= query.From && e.Date <= query.To
                join t in db.FinancialTransactions on e.TransactionId equals t.Id into tt
                from t in tt.DefaultIfEmpty()
                group e by new { e.EntryType, e.CategoryId, InterFund = t != null && t.IsInterFund } into g
                select new { g.Key.EntryType, g.Key.CategoryId, g.Key.InterFund, Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);
        Dictionary<Guid, string> names = await LedgerMath.CategoryNamesAsync(db, ct);

        decimal Sum(LedgerEntryType type) => groups.Where(g => g.EntryType == type).Sum(g => g.Sum);
        IReadOnlyList<CategoryAmount> ByCategory(LedgerEntryType type, int sign) => [.. groups
            .Where(g => g.EntryType == type)
            .GroupBy(g => g.CategoryId)
            .Select(g => new CategoryAmount(g.Key, g.Key is Guid c ? names.GetValueOrDefault(c) : null, sign * g.Sum(x => x.Sum)))
            .OrderByDescending(c => c.Amount).ThenBy(c => c.CategoryNameAr)];

        decimal opening = accounts.Sum(a => a.Opening);
        decimal closing = accounts.Sum(a => a.Closing);
        return Result.Success(new FundStatement(
            fund.Id, fund.NameAr, fund.Kind.ToString(), query.From, query.To, opening, Sum(LedgerEntryType.Opening),
            Sum(LedgerEntryType.Income), -Sum(LedgerEntryType.Expense),
            Sum(LedgerEntryType.TransferIn) + Sum(LedgerEntryType.FundIn), -Sum(LedgerEntryType.TransferOut) - Sum(LedgerEntryType.FundOut),
            groups.Where(g => g.EntryType == LedgerEntryType.FundIn || g.EntryType == LedgerEntryType.TransferIn && g.InterFund).Sum(g => g.Sum),
            -groups.Where(g => g.EntryType == LedgerEntryType.FundOut || g.EntryType == LedgerEntryType.TransferOut && g.InterFund).Sum(g => g.Sum),
            Sum(LedgerEntryType.AdjustmentIn), -Sum(LedgerEntryType.AdjustmentOut),
            Sum(LedgerEntryType.ReversalIn), -Sum(LedgerEntryType.ReversalOut),
            closing, ByCategory(LedgerEntryType.Income, 1), ByCategory(LedgerEntryType.Expense, -1), accounts));
    }
}

internal sealed class GetAccountStatementValidator : AbstractValidator<GetAccountStatementQuery>
{
    public GetAccountStatementValidator()
    {
        RuleFor(q => q.AccountId).NotEmpty().WithMessage("الحساب مطلوب.");
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000).WithMessage("رقم الصفحة غير صالح.");
        RuleFor(q => q).Must(q => q.PageSize >= 1 && q.PageSize <= (q.Export ? 5000 : 200))
            .WithName("PageSize").WithMessage("حجم الصفحة يجب أن يكون بين 1 و200 (حتى 5000 عند التصدير).");
        // The date only: a running balance means nothing in another order.
        this.ApplySortRules(q => q.Sort, ["date"]);
    }
}

/// <summary>
/// Finance.Reports.View - the account statement: every ledger row of one account in the period, oldest first
/// (date, posting time, id) or, with <c>sort=-date</c>, exactly reversed, with the balance after it, its document number,
/// category and counter-party. A page needs no other page: oldest first it starts from the opening plus every row skipped
/// (one aggregate), newest first from the closing minus every row skipped. The newest row's running balance equals
/// <c>Closing</c> (Σ ledger ≤ To), proved against psql. Counter-party names come from one batch per directory.
/// The account is in scope or 404; then every fund's movement on it counts, so the balance is right whoever asks. A movement
/// whose document the caller may not see is not named (<see cref="WholeAccount.OtherFundMovement"/>).
/// </summary>
internal sealed class GetAccountStatementHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, IEmployeeDirectory employees)
    : IQueryHandler<GetAccountStatementQuery, AccountStatement>
{
    public async Task<Result<AccountStatement>> HandleAsync(GetAccountStatementQuery query, CancellationToken ct = default)
    {
        FinancialAccount? account = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == query.AccountId, ct);
        if (account is null)
        {
            return Result.Failure<AccountStatement>(FinanceErrors.AccountNotFound);
        }

        IQueryable<MoneyLedgerEntry> ledger = WholeAccount.Ledger(db, account.Id);
        decimal opening = await ledger.Where(e => e.Date < query.From).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        decimal closing = await ledger.Where(e => e.Date <= query.To).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        bool newestFirst = ReportSort.Parse(query.Sort) is { Descending: true };
        IQueryable<MoneyLedgerEntry> period = ledger.Where(e => e.Date >= query.From && e.Date <= query.To)
            .OrderBySort(e => e.Date, newestFirst).ThenBySort(e => e.PostedAtUtc, newestFirst).ThenBySort(e => e.Id, newestFirst);
        int total = await period.CountAsync(ct);
        int skip = (query.Page - 1) * query.PageSize;
        decimal skipped = skip == 0 ? 0m : await period.Take(skip).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        var rows = await period.Skip(skip).Take(query.PageSize)
            .GroupJoin(db.FinancialTransactions.ApplyFundScope(fundContext), e => e.TransactionId, t => t.Id, (e, tt) => new { e, tt })
            .SelectMany(x => x.tt.DefaultIfEmpty(), (x, t) => new
            {
                x.e.Id,
                x.e.Date,
                x.e.EntryType,
                x.e.Amount,
                x.e.FundId,
                x.e.TransactionId,
                x.e.CategoryId,
                x.e.PostedBy,
                x.e.PostedAtUtc,
                Number = t == null ? null : t.Number,
                Type = t == null ? (TransactionType?)null : t.Type,
                Reference = t == null ? null : t.Reference,
                Supplier = t == null ? null : t.PayeeSupplierId ?? t.SourceSupplierId,
                Beneficiary = t == null ? null : t.PayeeFamilyId,
                Text = t == null ? null : t.PayeeText ?? t.SourceText,
                Other = t == null ? null : t.FromAccountId == account.Id ? t.ToAccountId : t.ToAccountId == account.Id ? t.FromAccountId : null,
            })
            .ToListAsync(ct);

        Dictionary<Guid, string> categories = await LedgerMath.CategoryNamesAsync(db, ct);
        Guid[] supplierIds = [.. rows.Where(r => r.Supplier is not null).Select(r => r.Supplier!.Value).Distinct()];
        Guid[] beneficiaryIds = [.. rows.Where(r => r.Beneficiary is not null).Select(r => r.Beneficiary!.Value).Distinct()];
        Guid[] otherIds = [.. rows.Where(r => r.Other is not null).Select(r => r.Other!.Value).Distinct()];
        Dictionary<Guid, string> supplierNames = supplierIds.Length == 0 ? [] : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        Dictionary<Guid, string> beneficiaryNames = beneficiaryIds.Length == 0 ? [] : (await beneficiaries.GetAsync(beneficiaryIds, ct)).ToDictionary(b => b.Id, b => b.FullNameAr);
        Dictionary<Guid, string> accountNames = otherIds.Length == 0 ? [] : await db.FinancialAccounts.AsNoTracking()
            .Where(a => otherIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);

        var openings = rows.Where(r => r.EntryType == LedgerEntryType.Opening && fundContext.CanAccess(r.FundId)).ToList();
        Dictionary<Guid, string> enteredBy = openings.Count == 0
            ? [] : (await employees.GetAsync([.. openings.Select(r => r.PostedBy).Distinct()], ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        Guid[] rowFunds = [.. rows.Select(r => r.FundId).Distinct()];
        Dictionary<Guid, string> fundNames = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => rowFunds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);

        // `Running` is always the balance after the row: oldest first the row is added before it is shown, newest first it is
        // taken off after.
        decimal balance = newestFirst ? closing - skipped : opening + skipped;
        List<AccountStatementRow> result = [];
        foreach (var r in rows)
        {
            decimal running = newestFirst ? balance : balance + r.Amount;
            balance = newestFirst ? balance - r.Amount : running;
            // The join finds only a document in scope. An opening row has no document: its own fund decides.
            if (r.TransactionId is null ? !fundContext.CanAccess(r.FundId) : r.Number is null)
            {
                result.Add(new AccountStatementRow(
                    r.Id, r.Date, r.EntryType.ToString(), r.Amount, running, null, null, null, null, WholeAccount.OtherFundMovement, null, OtherFund: true));
                continue;
            }

            string? counterparty = r.Supplier is Guid s ? supplierNames.GetValueOrDefault(s)
                : r.Beneficiary is Guid b ? beneficiaryNames.GetValueOrDefault(b)
                : r.Other is Guid o ? accountNames.GetValueOrDefault(o)
                : r.Text;
            result.Add(new AccountStatementRow(
                r.Id, r.Date, r.EntryType.ToString(), r.Amount, running, r.TransactionId, r.Number, r.Type?.ToString(),
                r.CategoryId is Guid c ? categories.GetValueOrDefault(c) : null, counterparty, r.Reference,
                EnteredByNameAr: r.EntryType == LedgerEntryType.Opening ? enteredBy.GetValueOrDefault(r.PostedBy) : null,
                EnteredAtUtc: r.EntryType == LedgerEntryType.Opening ? r.PostedAtUtc : null,
                FundNameAr: fundNames.GetValueOrDefault(r.FundId)));
        }

        return Result.Success(new AccountStatement(
            account.Id, account.Number, account.NameAr, account.Type.ToString(), query.From, query.To, opening, closing,
            result, total, query.Page, query.PageSize));
    }
}

internal sealed class GetBalancesValidator : AbstractValidator<GetBalancesQuery>
{
    public GetBalancesValidator() => RuleFor(q => q.AsOf).Must(d => d is null || d.Value.Year <= 2100).WithMessage("التاريخ خارج النطاق.");
}

/// <summary>Finance.Reports.View - balances as of a date (default today): per fund in scope, the sum of its movements ≤ AsOf
/// (<see cref="FundBalances"/>) by account and type, with cash and bank totals (FR-43/44). Three commands: the sums, their
/// accounts, the funds.</summary>
internal sealed class GetBalancesHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : IQueryHandler<GetBalancesQuery, BalancesReport>
{
    public async Task<Result<BalancesReport>> HandleAsync(GetBalancesQuery query, CancellationToken ct = default)
    {
        DateOnly asOf = query.AsOf ?? OrganizationCalendar.Today(timeProvider);
        Guid[]? funds = await FundPockets.WithAsync(db, query.FundId, ct);
        List<FundAccountPart> parts = await FundBalances.PartsAsync(
            db,
            db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.Date <= asOf && (funds == null || funds.Contains(e.FundId))), ct);
        List<FundBalance> byFund = await LedgerMath.ByFundAsync(db, parts, query.FundId, ct);
        decimal cashTotal = byFund.Where(f => f.ParentFundId is null).Sum(f => f.Cash);
        decimal bankTotal = byFund.Where(f => f.ParentFundId is null).Sum(f => f.Bank);
        return Result.Success(new BalancesReport(asOf, cashTotal, bankTotal, cashTotal + bankTotal, byFund));
    }
}

internal sealed class GetMovementReportValidator : AbstractValidator<GetMovementReportQuery>
{
    public GetMovementReportValidator()
    {
        RuleFor(q => q.AccountType).Must(t => EnumInput.TryParseDefined(t, out AccountType _)).WithMessage("نوع الحساب يجب أن يكون نقدية أو بنك.");
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>Finance.Reports.View - cash movement / bank movement (FR-43/44): the account movement of every account of one
/// type in scope, grouped by account, with totals; each line is that account's statement. With a fund: that fund's part of each
/// account instead, so the totals are the fund's own cash or bank (<see cref="LedgerMath.FundMovementsAsync"/>).</summary>
internal sealed class GetMovementReportHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetMovementReportQuery, MovementReport>
{
    public async Task<Result<MovementReport>> HandleAsync(GetMovementReportQuery query, CancellationToken ct = default)
    {
        EnumInput.TryParseDefined(query.AccountType, out AccountType type);
#pragma warning disable AMS0002 // without a fund: every movement of the accounts gated just below, so each line equals that account's statement
        List<AccountMovement> accounts = query.FundId is Guid fundId
            ? await LedgerMath.FundMovementsAsync(db, fundContext, fundId, type, query.From, query.To, ct)
            : await LedgerMath.MovementsAsync(WholeAccount.Ledger(db),
                db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Type == type), query.From, query.To, ct);
#pragma warning restore AMS0002
        return Result.Success(new MovementReport(
            type.ToString(), query.From, query.To, accounts.Sum(a => a.Opening), accounts.Sum(a => a.In), accounts.Sum(a => a.Out),
            accounts.Sum(a => a.Closing), accounts));
    }
}

internal sealed class GetIncomeExpenseValidator : AbstractValidator<GetIncomeExpenseQuery>
{
    public GetIncomeExpenseValidator()
    {
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>
/// Finance.Reports.View - income &amp; expense by category × month, by fund and by account (FR-21: transfers and
/// adjustments excluded). One command: the period's Income/Expense ledger rows plus the reversal rows whose ORIGINAL
/// document was an income or an expense, grouped by fund, account, category, month and entry type. <c>Amount</c> is the
/// gross approved figure (equal to the fund statement's Income/Expense); <c>Reversed</c> is what approved reversals took
/// back in that category and month.
/// </summary>
internal sealed class GetIncomeExpenseHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetIncomeExpenseQuery, IncomeExpenseReport>
{
    public async Task<Result<IncomeExpenseReport>> HandleAsync(GetIncomeExpenseQuery query, CancellationToken ct = default)
    {
        Guid[]? asked = await FundPockets.WithAsync(db, query.FundId, ct);
        var groups = await (
                from e in db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
                where e.Date >= query.From && e.Date <= query.To
                    && (asked == null || asked.Contains(e.FundId))
                    && (query.AccountId == null || e.AccountId == query.AccountId)
                    && (query.CategoryId == null || e.CategoryId == query.CategoryId)
                join t in db.FinancialTransactions on e.TransactionId equals t.Id
                join o in db.FinancialTransactions on t.ReversesTransactionId equals o.Id into oo
                from o in oo.DefaultIfEmpty()
                where e.EntryType == LedgerEntryType.Income || e.EntryType == LedgerEntryType.Expense
                    || o != null && (o.Type == TransactionType.Income || o.Type == TransactionType.Expense)
                group e by new { e.FundId, e.AccountId, e.CategoryId, e.Date.Year, e.Date.Month, e.EntryType, OriginalIncome = o != null && o.Type == TransactionType.Income } into g
                select new { g.Key.FundId, g.Key.AccountId, g.Key.CategoryId, g.Key.Year, g.Key.Month, g.Key.EntryType, g.Key.OriginalIncome, Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        Dictionary<Guid, string> categories = await LedgerMath.CategoryNamesAsync(db, ct);
        Guid[] fundIds = [.. groups.Select(g => g.FundId).Distinct()];
        Guid[] accountIds = [.. groups.Select(g => g.AccountId).Distinct()];
        List<FundLine> funds = await FundTree.ListAsync(LedgerMath.FundsOf(db, fundIds, query.FundId).OrderBy(f => f.NameAr).ThenBy(f => f.Id), ct);
        Dictionary<Guid, string> accountNames = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);

        // Per group: which side it counts on, and whether it is the gross figure or a reversal.
        var classified = groups.Select(g => new
        {
            g.FundId,
            g.AccountId,
            g.CategoryId,
            Month = $"{g.Year:0000}-{g.Month:00}",
            Income = g.EntryType == LedgerEntryType.Income || g.EntryType is LedgerEntryType.ReversalIn or LedgerEntryType.ReversalOut && g.OriginalIncome,
            Reversal = g.EntryType is LedgerEntryType.ReversalIn or LedgerEntryType.ReversalOut,
            g.Sum,
        }).ToList();

        // Income is positive in the ledger, expense negative; a reversal row carries the opposite sign of its original.
        List<IncomeExpenseRow> rows = [.. classified
            .GroupBy(x => new { x.CategoryId, x.Month, x.Income })
            .Select(g => new IncomeExpenseRow(
                g.Key.CategoryId, g.Key.CategoryId is Guid c ? categories.GetValueOrDefault(c) : null, g.Key.Income ? "Income" : "Expense", g.Key.Month,
                g.Where(x => !x.Reversal).Sum(x => g.Key.Income ? x.Sum : -x.Sum),
                g.Where(x => x.Reversal).Sum(x => g.Key.Income ? -x.Sum : x.Sum)))
            .OrderBy(r => r.Month).ThenBy(r => r.Direction).ThenBy(r => r.CategoryNameAr)];

        IncomeExpenseGroup Group(Guid id, string nameAr, Guid? parentId, Func<Guid, Guid, bool> isIn)
        {
            var own = classified.Where(x => !x.Reversal && isIn(x.FundId, x.AccountId)).ToList();
            return new IncomeExpenseGroup(id, nameAr, own.Where(x => x.Income).Sum(x => x.Sum), -own.Where(x => !x.Income).Sum(x => x.Sum), parentId);
        }

        HashSet<Guid> grossFunds = [.. classified.Where(x => !x.Reversal).Select(x => x.FundId)];
        IReadOnlyList<IncomeExpenseGroup> byFund = [.. funds.Where(f => f.With.Any(grossFunds.Contains))
            .Select(f => Group(f.Id, f.NameAr, f.ParentId, (fund, _) => f.With.Contains(fund)))];
        IReadOnlyList<IncomeExpenseGroup> byAccount = [.. classified.Where(x => !x.Reversal).Select(x => x.AccountId).Distinct()
            .Select(id => Group(id, accountNames.GetValueOrDefault(id, string.Empty), null, (_, account) => account == id))
            .OrderBy(x => x.NameAr)];

        return Result.Success(new IncomeExpenseReport(
            query.From, query.To, rows.Where(r => r.Direction == "Income").Sum(r => r.Amount), rows.Where(r => r.Direction == "Expense").Sum(r => r.Amount),
            rows.Where(r => r.Direction == "Income").Sum(r => r.Reversed), rows.Where(r => r.Direction == "Expense").Sum(r => r.Reversed),
            rows, byFund, byAccount));
    }
}
