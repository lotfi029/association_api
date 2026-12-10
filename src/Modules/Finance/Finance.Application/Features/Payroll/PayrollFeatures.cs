using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Entries;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Payroll;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Payroll;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Payroll;

// Rev. 2 L7 - payroll posting «ترحيل الرواتب» (§3.6, SR-8; review A1, R2, R3, R7; D-19, D-20). Department totals only:
// nothing here ever reads or stores an employee id or name (SR-8.5). Every route needs Finance.Payroll.Post to write and
// Finance.Payroll.View to read; a sheet is visible with AllFunds or at least one line fund in scope, and every write needs
// all its line funds (404 otherwise).

/// <summary>The posting row lock - rank 0 in the Finance lock order: posting → its documents (by Id) → its owed entries.</summary>
internal static class PayrollLock
{
    public static Task LockAsync(FinanceDbContext db, Guid postingId, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"PayrollPostings\" WHERE \"Id\" = {postingId} FOR UPDATE")
            .ToListAsync(ct);
}

internal static class PayrollRules
{
    private static readonly string[] MonthNames =
        ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];

    /// <summary>«سبتمبر 2026».</summary>
    public static string MonthLabel(int year, int month) => $"{MonthNames[month - 1]} {year}";

    /// <summary>The sheet in scope (AllFunds, or a line fund in scope), tracked, after the caller took <see cref="PayrollLock"/>.</summary>
    public static async Task<PayrollPosting?> LoadAsync(FinanceDbContext db, IFundContext fundContext, Guid id, CancellationToken ct) =>
        await db.PayrollPostings.ApplyFundScope(db, fundContext).FirstOrDefaultAsync(p => p.Id == id, ct);

    /// <summary>Every line fund in scope - a write needs all of them (404 otherwise, the scope rule).</summary>
    public static async Task<Result> AllFundsInScopeAsync(FinanceDbContext db, IFundContext fundContext, IEnumerable<Guid> fundIds, CancellationToken ct)
    {
        foreach (Guid fundId in fundIds.Distinct())
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure(PayrollErrors.NotFound);
            }
        }

        return Result.Success();
    }

    /// <summary>R3: an error that names the fund it is about (<c>Extensions.fundId</c>, <c>Extensions.fundNameAr</c>).</summary>
    public static Error ForFund(Error error, Guid fundId, string fundNameAr) =>
        error with { Extensions = new Dictionary<string, object?> { ["fundId"] = fundId, ["fundNameAr"] = fundNameAr } };
}

internal sealed class CreatePayrollValidator : AbstractValidator<CreatePayrollCommand>
{
    public CreatePayrollValidator()
    {
        RuleFor(c => c.Month).InclusiveBetween(1, 12).WithMessage("الشهر من 1 إلى 12.");
        RuleFor(c => c.Year).InclusiveBetween(2000, 2100).WithMessage("السنة من 2000 إلى 2100.");
    }
}

/// <summary>Finance.Payroll.Post. One live sheet per month (409 <c>Payroll.MonthAlreadyPosted</c>). One line per active HR
/// department: headcount from HR; amounts and fund from the last posted month that had that department, else 0 and the
/// D-11 default fund (a name containing «مطبخ» → the Kitchen fund, else General).</summary>
internal sealed class CreatePayrollHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IEmployeeDirectory employees)
    : ICommandHandler<CreatePayrollCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreatePayrollCommand command, CancellationToken ct = default)
    {
        // One live sheet per month, organisation-wide (the partial unique index UX_PayrollPostings_Month_Live backs it).
        if (await db.PayrollPostings.AnyAsync(p => p.Year == command.Year && p.Month == command.Month && p.Status != PayrollStatus.Reversed, ct))
        {
            return Result.Failure<Guid>(PayrollErrors.MonthAlreadyPosted);
        }

        IReadOnlyList<DepartmentHeadcountRef> departments = await employees.GetDepartmentHeadcountsAsync(activeOnly: true, ct);
        Guid? lastPostedId = await db.PayrollPostings.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(p => p.Status == PayrollStatus.Posted && !p.NoPayroll)
            .OrderByDescending(p => p.Year).ThenByDescending(p => p.Month)
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        Dictionary<Guid, PayrollPostingLine> previous = lastPostedId is Guid lp
            ? await db.PayrollPostingLines.AsNoTracking().ApplyFundScope(fundContext).Where(l => l.PostingId == lp).ToDictionaryAsync(l => l.DepartmentId, ct)
            : [];
        var systemFunds = await db.Funds.AsNoTracking().Where(f => f.Kind == FundKind.General || f.Kind == FundKind.Kitchen).Select(f => new { f.Id, f.Kind }).ToListAsync(ct);
        Guid general = systemFunds.First(f => f.Kind == FundKind.General).Id;
        Guid kitchen = systemFunds.First(f => f.Kind == FundKind.Kitchen).Id;

        string number = await DocumentNumbering.NextAsync(db, "prl", "PRL", ct);
        Result<PayrollPosting> postingResult = PayrollPosting.Create(number, command.Year, command.Month, Guid.Parse(currentUser.UserId!));
        if (postingResult.IsFailure)
        {
            return postingResult.Error;
        }

        PayrollPosting posting = postingResult.Value!;
        var lines = new List<PayrollPostingLine>();
        foreach (DepartmentHeadcountRef d in departments)
        {
            PayrollPostingLine? last = previous.GetValueOrDefault(d.Id);
            Guid fund = last?.FundId ?? (d.NameAr.Contains("مطبخ", StringComparison.Ordinal) ? kitchen : general);
            Result<PayrollPostingLine> lineResult = PayrollPostingLine.Create(posting.Id, d.Id, d.NameAr, d.Headcount, fund);
            if (lineResult.IsFailure)
            {
                return lineResult.Error;
            }

            PayrollPostingLine line = lineResult.Value!;
            if (last is not null)
            {
                Result setAmountsResult2 = line.SetAmounts(last.Gross, last.Insurance, last.Tax, last.Other, last.EmployerShare, fund);
                if (setAmountsResult2.IsFailure)
                {
                    return setAmountsResult2.Error;
                }

            }

            lines.Add(line);
        }

        Result scope = await PayrollRules.AllFundsInScopeAsync(db, fundContext, lines.Select(l => l.FundId), ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result setTotalsResult2 = posting.SetTotals(lines);
        if (setTotalsResult2.IsFailure)
        {
            return setTotalsResult2.Error;
        }

        db.PayrollPostings.Add(posting);
        db.AddRange(lines);
        await db.SaveChangesAsync(ct);
        return Result.Success(posting.Id);
    }
}

internal sealed class UpdatePayrollLinesValidator : AbstractValidator<UpdatePayrollLinesCommand>
{
    public UpdatePayrollLinesValidator()
    {
        RuleFor(c => c.Lines).NotEmpty().WithMessage("أدخل قسمًا واحدًا على الأقل.");
        RuleFor(c => c.Lines).Must(l => l is null || l.Select(x => x.DepartmentId).Distinct().Count() == l.Count).WithMessage("القسم مكرر.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.FundId).NotEmpty().WithMessage("الصندوق مطلوب.");
            l.RuleFor(x => x.Gross).GreaterThanOrEqualTo(0).LessThanOrEqualTo(100_000_000).PrecisionScale(18, 2, true).WithMessage("الإجمالي صفر أو أكثر وبقرشين على الأكثر.");
            l.RuleFor(x => x.Insurance).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("التأمينات صفر أو أكثر.");
            l.RuleFor(x => x.Tax).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("الضرائب صفر أو أكثر.");
            l.RuleFor(x => x.Other).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("الاستقطاعات الأخرى صفر أو أكثر.");
            l.RuleFor(x => x.EmployerShare).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("حصة الجمعية صفر أو أكثر.");
            l.RuleFor(x => x).Must(x => x.Gross - x.Insurance - x.Tax - x.Other >= 0).WithName("Net").WithMessage("الاستقطاعات أكبر من الإجمالي.");
        });
    }
}

/// <summary>Finance.Payroll.Post. Draft only; each fund active and in scope.</summary>
internal sealed class UpdatePayrollLinesHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<UpdatePayrollLinesCommand>
{
    public async Task<Result> HandleAsync(UpdatePayrollLinesCommand command, CancellationToken ct = default)
    {
        await PayrollLock.LockAsync(db, command.Id, ct);
        PayrollPosting? posting = await PayrollRules.LoadAsync(db, fundContext, command.Id, ct);
        if (posting is null)
        {
            return Result.Failure(PayrollErrors.NotFound);
        }

        if (posting.Status != PayrollStatus.Draft || posting.NoPayroll)
        {
            return Result.Failure(PayrollErrors.NotDraft);
        }

        List<PayrollPostingLine> lines = await db.PayrollPostingLines.Where(l => l.PostingId == posting.Id).ToListAsync(ct);
        foreach (Guid fundId in lines.Select(l => l.FundId).Concat(command.Lines.Select(l => l.FundId)).Distinct())
        {
            if ((await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct)).IsFailure)
            {
                return Result.Failure(PayrollErrors.NotFound);
            }
        }

        Guid[] fundIds = [.. command.Lines.Select(l => l.FundId).Distinct()];
        if (await db.Funds.CountAsync(f => fundIds.Contains(f.Id) && f.IsActive, ct) != fundIds.Length)
        {
            return Result.Failure(FinanceErrors.FundInactive);
        }

        foreach (PayrollLineInput input in command.Lines)
        {
            PayrollPostingLine? line = lines.FirstOrDefault(l => l.DepartmentId == input.DepartmentId);
            if (line is null)
            {
                return Result.Failure(PayrollErrors.LineNotFound);
            }

            Result setAmountsResult = line.SetAmounts(input.Gross, input.Insurance, input.Tax, input.Other, input.EmployerShare, input.FundId);
            if (setAmountsResult.IsFailure)
            {
                return setAmountsResult.Error;
            }

        }

        Result setTotalsResult = posting.SetTotals(lines);
        if (setTotalsResult.IsFailure)
        {
            return setTotalsResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Payroll.Post. SR-8.4: the Draft's lines are dropped (Draft data, nothing posted from them - a recorded
/// BR-007 exception like a Draft receipt line) and the month is Posted with no documents.</summary>
internal sealed class MarkNoPayrollHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<MarkNoPayrollCommand>
{
    public async Task<Result> HandleAsync(MarkNoPayrollCommand command, CancellationToken ct = default)
    {
        await PayrollLock.LockAsync(db, command.Id, ct);
        PayrollPosting? posting = await PayrollRules.LoadAsync(db, fundContext, command.Id, ct);
        if (posting is null)
        {
            return Result.Failure(PayrollErrors.NotFound);
        }

        if (posting.Status != PayrollStatus.Draft)
        {
            return Result.Failure(PayrollErrors.NotDraft);
        }

        List<PayrollPostingLine> lines = await db.PayrollPostingLines.Where(l => l.PostingId == posting.Id).ToListAsync(ct);
        foreach (Guid fundId in lines.Select(l => l.FundId).Distinct())
        {
            if ((await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct)).IsFailure)
            {
                return Result.Failure(PayrollErrors.NotFound);
            }
        }

        db.RemoveRange(lines);
        Result markNoPayrollResult = posting.MarkNoPayroll(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (markNoPayrollResult.IsFailure)
        {
            return markNoPayrollResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class PostPayrollValidator : AbstractValidator<PostPayrollCommand>
{
    public PostPayrollValidator()
    {
        RuleFor(c => c.Accounts).NotNull().WithMessage("اختر حساب الصرف لكل صندوق.");
        RuleFor(c => c.Accounts).Must(a => a is null || a.Select(x => x.FundId).Distinct().Count() == a.Count).WithMessage("صندوق مكرر.");
    }
}

/// <summary>
/// Finance.Payroll.Post. In one transaction, after the posting lock and the scope check:
/// <list type="number">
/// <item>Σ net &gt; 0 (409 <c>Payroll.NothingToPost</c>);</item>
/// <item>A1: exactly one active account of each fund with net pay, and no other (409 <c>Payroll.AccountFundMismatch</c>,
/// the funds in <c>Extensions.funds</c>);</item>
/// <item>R3: everything is dated on the posting day; a fund reconciled on/after it → 409 <c>Finance.PeriodReconciled</c>,
/// a net that the account can't cover (less what is already reserved) → 409 <c>Finance.InsufficientBalance</c>, each
/// naming the fund (<c>Extensions.fundId</c>/<c>fundNameAr</c>) - and nothing is created;</item>
/// <item>one net-pay Expense per fund («الرواتب والأجور», <c>PayrollPostingId</c>), posted in the same transaction
/// (approvals removed, 2026-12-10);</item>
/// <item>D-19: the owed entries (E7, system, auto-approved by the poster), one per fund and kind, zero skipped: WeOwe
/// «التأمينات الاجتماعية» → «الرواتب والأجور» (employee insurance), WeOwe «مصلحة الضرائب» → «الرواتب والأجور» (tax),
/// WeOwe «التأمينات الاجتماعية» → «حصة الجمعية في التأمينات» (employer share).</item>
/// </list>
/// </summary>
internal sealed class PostPayrollHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : ICommandHandler<PostPayrollCommand, PayrollPostResult>
{
    public const string SocialInsurance = "التأمينات الاجتماعية";
    public const string TaxAuthority = "مصلحة الضرائب";

    public async Task<Result<PayrollPostResult>> HandleAsync(PostPayrollCommand command, CancellationToken ct = default)
    {
        await PayrollLock.LockAsync(db, command.Id, ct);
        PayrollPosting? posting = await PayrollRules.LoadAsync(db, fundContext, command.Id, ct);
        if (posting is null)
        {
            return Result.Failure<PayrollPostResult>(PayrollErrors.NotFound);
        }

        List<PayrollPostingLine> lines = await db.PayrollPostingLines.Where(l => l.PostingId == posting.Id).ToListAsync(ct);
        Result scope = await PayrollRules.AllFundsInScopeAsync(db, fundContext, lines.Select(l => l.FundId), ct);
        if (scope.IsFailure)
        {
            return Result.Failure<PayrollPostResult>(scope.Error);
        }

        if (posting.Status != PayrollStatus.Draft || posting.NoPayroll)
        {
            return Result.Failure<PayrollPostResult>(PayrollErrors.NotDraft);
        }

        if (lines.Sum(l => l.Net) <= 0)
        {
            return Result.Failure<PayrollPostResult>(PayrollErrors.NothingToPost);
        }

        var byFund = lines.GroupBy(l => l.FundId)
            .Select(g => new { FundId = g.Key, Net = g.Sum(l => l.Net), Insurance = g.Sum(l => l.Insurance), Tax = g.Sum(l => l.Tax), Share = g.Sum(l => l.EmployerShare) })
            .Where(f => f.Net > 0 || f.Insurance > 0 || f.Tax > 0 || f.Share > 0)
            .OrderBy(f => f.FundId)
            .ToList();
        Guid[] fundIds = [.. byFund.Select(f => f.FundId)];
        Dictionary<Guid, string> fundNames = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] payingFunds = [.. byFund.Where(f => f.Net > 0).Select(f => f.FundId)];
        Guid[] accountIds = [.. command.Accounts.Select(a => a.AccountId)];
        var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => accountIds.Contains(a.Id)).Select(a => new { a.Id, a.FundId, a.IsActive }).ToListAsync(ct);
        bool accountsMatch = command.Accounts.Count == payingFunds.Length
            && payingFunds.All(f => command.Accounts.Any(a => a.FundId == f && accounts.Any(x => x.Id == a.AccountId && x.FundId == f && x.IsActive)));
        if (!accountsMatch)
        {
            return Result.Failure<PayrollPostResult>(PayrollErrors.AccountFundMismatch with
            {
                Extensions = new Dictionary<string, object?>
                {
                    ["funds"] = payingFunds.Select(f => new { fundId = f, fundNameAr = fundNames.GetValueOrDefault(f, "") }).ToList(),
                },
            });
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        foreach (Guid fundId in fundIds)
        {
            Result date = await EntryRules.DateRuleAsync(db, fundContext, timeProvider, fundId, today, ct);
            if (date.IsFailure)
            {
                return Result.Failure<PayrollPostResult>(PayrollRules.ForFund(date.Error, fundId, fundNames.GetValueOrDefault(fundId, "")));
            }
        }

        string label = PayrollRules.MonthLabel(posting.Year, posting.Month);
        var poster = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var refs = new TransactionRefs(suppliers, beneficiaries);
        Dictionary<string, Guid> categories = await db.TransactionCategories.AsNoTracking()
            .Where(c => c.Code == TransactionCategory.SystemCodes.Payroll || c.Code == TransactionCategory.SystemCodes.PayrollInsurance)
            .ToDictionaryAsync(c => c.Code!, c => c.Id, ct);
        Guid payrollCategory = categories[TransactionCategory.SystemCodes.Payroll];
        Guid shareCategory = categories[TransactionCategory.SystemCodes.PayrollInsurance];

        var payments = new List<PayrollPostDocument>();
        foreach (var fund in byFund.Where(f => f.Net > 0))
        {
            Guid accountId = command.Accounts.First(a => a.FundId == fund.FundId).AccountId;
            string fundName = fundNames.GetValueOrDefault(fund.FundId, "");
            Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
                db, fundContext, timeProvider, refs, TransactionType.Expense, today, accountId, payrollCategory, null, null, null, null,
                allowReservedCategory: false, ct);
            if (checkd.IsFailure)
            {
                return Result.Failure<PayrollPostResult>(PayrollRules.ForFund(checkd.Error, fund.FundId, fundName));
            }

            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == accountId).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, accountId, Guid.Empty, ct);
            if (fund.Net > balance - reserved)
            {
                return Result.Failure<PayrollPostResult>(PayrollRules.ForFund(FinanceErrors.InsufficientBalance, fund.FundId, fundName));
            }

            string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
            Result<FinancialTransaction> expenseResult = FinancialTransaction.NewExpense(
                number, today, fund.Net, accountId, fund.FundId, checkd.Value!.FundKind, payrollCategory, null, null, null, $"رواتب {label}",
                posting.Number, $"صافي رواتب {label}", null, poster, payrollPostingId: posting.Id);
            if (expenseResult.IsFailure)
            {
                return expenseResult.Error;
            }

            FinancialTransaction expense = expenseResult.Value!;
            Result submitResult2 = expense.Submit(poster, now);
            if (submitResult2.IsFailure)
            {
                return submitResult2.Error;
            }

            db.FinancialTransactions.Add(expense);
            foreach (PayrollPostingLine line in lines.Where(l => l.FundId == fund.FundId))
            {
                line.LinkTransaction(expense.Id);
            }

            payments.Add(new PayrollPostDocument(expense.Id, number, fund.FundId, fundName, fund.Net));
        }

        var owed = new List<PayrollPostEntry>();
        foreach (var fund in byFund)
        {
            string fundName = fundNames.GetValueOrDefault(fund.FundId, "");
            (decimal Amount, string Party, Guid Category, string What)[] kinds =
            [
                (fund.Insurance, SocialInsurance, payrollCategory, $"تأمينات رواتب {label}"),
                (fund.Tax, TaxAuthority, payrollCategory, $"ضريبة رواتب {label}"),
                (fund.Share, SocialInsurance, shareCategory, $"حصة الجمعية في التأمينات {label}"),
            ];
            foreach ((decimal amount, string party, Guid category, string what) in kinds.Where(k => k.Amount > 0))
            {
                string number = await DocumentNumbering.NextAsync(db, "stl", "STL", ct);
                Result<SimpleEntry> entryResult = SimpleEntry.Create(
                    number, EntryTemplate.Payroll, today, amount, EntryPlace.WeOwe, EntryPlace.ExpenseType, null, category, null, party, fund.FundId,
                    null, null, null, what, null, posting.Number, poster, isSystemGenerated: true, payrollPostingId: posting.Id);
                if (entryResult.IsFailure)
                {
                    return entryResult.Error;
                }

                SimpleEntry entry = entryResult.Value!;
                Result submitResult = entry.Submit(poster, now);
                if (submitResult.IsFailure)
                {
                    return submitResult.Error;
                }

                Result approveResult = entry.Approve(poster, now);
                if (approveResult.IsFailure)
                {
                    return approveResult.Error;
                }

                db.SimpleEntries.Add(entry);
                owed.Add(new PayrollPostEntry(entry.Id, number, fund.FundId, fundName, party, amount));
            }
        }

        Result postResult = posting.Post(poster, now);
        if (postResult.IsFailure)
        {
            return postResult.Error;
        }

        await db.SaveChangesAsync(ct);

        // Approvals removed (2026-12-10): each net-pay expense posts now, through the one posting path (owned document - no
        // second document lock; the account lock, balance and period checks are TransactionApproval's). One short fund
        // fails the whole sheet: the command's transaction rolls everything back (S3).
        foreach (PayrollPostDocument payment in payments)
        {
            FinancialTransaction expense = db.FinancialTransactions.Local.First(t => t.Id == payment.TransactionId);
            Result<FinancialTransaction> posted = await TransactionApproval.ApproveAsync(db, fundContext, expense.Id, poster, now, ct, ownedDocument: expense);
            if (posted.IsFailure)
            {
                return Result.Failure<PayrollPostResult>(PayrollRules.ForFund(posted.Error, payment.FundId, payment.FundNameAr));
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new PayrollPostResult(payments, owed));
    }
}

internal sealed class ReversePayrollValidator : AbstractValidator<ReversePayrollCommand>
{
    public ReversePayrollValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب حتى 500 حرف.");
}

/// <summary>
/// Finance.Payroll.Post. Lock order: the posting → its net-pay documents (by Id) → its owed entries (by Id).
/// R2: 409 <c>Payroll.HasApprovedPayments</c> only for an Approved net-pay document with no approved reversal (Rejected and
/// Cancelled ones are ignored); 409 <c>Entry.HasSettlements</c> for an owed entry with settlements. Otherwise the pending
/// documents are cancelled, the owed entries marked Reversed by the system (D-20) and the posting Reversed - the month is
/// free to post again.
/// </summary>
internal sealed class ReversePayrollHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReversePayrollCommand>
{
    public async Task<Result> HandleAsync(ReversePayrollCommand command, CancellationToken ct = default)
    {
        await PayrollLock.LockAsync(db, command.Id, ct);
        PayrollPosting? posting = await PayrollRules.LoadAsync(db, fundContext, command.Id, ct);
        if (posting is null)
        {
            return Result.Failure(PayrollErrors.NotFound);
        }

        List<Guid> lineFunds = await db.PayrollPostingLines.Where(l => l.PostingId == posting.Id).Select(l => l.FundId).ToListAsync(ct);
        Result scope = await PayrollRules.AllFundsInScopeAsync(db, fundContext, lineFunds, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (posting.Status != PayrollStatus.Posted)
        {
            return Result.Failure(PayrollErrors.NotPosted);
        }

        List<Guid> docIds = await db.FinancialTransactions.ApplyFundScope(fundContext)
            .Where(t => t.PayrollPostingId == posting.Id && t.ReversesTransactionId == null).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(ct);
        foreach (Guid docId in docIds)
        {
            await TransactionLock.LockAsync(db, docId, ct);
        }

        List<FinancialTransaction> docs = await db.FinancialTransactions.ApplyFundScope(fundContext).Where(t => docIds.Contains(t.Id)).ToListAsync(ct);
        if (docs.Any(d => d.Status == TransactionStatus.Approved && d.ReversedByTransactionId is null))
        {
            return Result.Failure(PayrollErrors.HasApprovedPayments);
        }

        List<Guid> entryIds = await db.SimpleEntries.ApplyFundScope(fundContext).Where(e => e.PayrollPostingId == posting.Id).Select(e => e.Id).ToListAsync(ct);
        await EntryLock.LockAsync(db, entryIds, ct);
        List<SimpleEntry> entries = await db.SimpleEntries.ApplyFundScope(fundContext).Where(e => entryIds.Contains(e.Id)).ToListAsync(ct);
        if (entries.Any(e => e.Status == EntryStatus.Approved && e.OpenAmount is decimal open && open != e.Amount))
        {
            return Result.Failure(EntryErrors.HasSettlements);
        }

        var who = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        string reason = command.Reason.Trim();
        foreach (FinancialTransaction doc in docs.Where(d => d.Status is TransactionStatus.Draft or TransactionStatus.PendingApproval))
        {
            Result cancelResult = doc.Cancel(who, now, $"عكس ترحيل الرواتب: {reason}");
            if (cancelResult.IsFailure)
            {
                return cancelResult.Error;
            }

        }

        foreach (SimpleEntry entry in entries.Where(e => e.Status == EntryStatus.Approved))
        {
            Result markReversedResult = entry.MarkReversed(null);
            if (markReversedResult.IsFailure)
            {
                return markReversedResult.Error;
            }

        }

        Result reverseResult = posting.Reverse(who, now, reason);
        if (reverseResult.IsFailure)
        {
            return reverseResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- reads ----------------

/// <summary>Finance.Payroll.View. Sheets with lines and linked documents (net-pay expenses and owed entries) - a fixed
/// number of queries.</summary>
internal sealed class GetPayrollsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetPayrollsQuery, IReadOnlyList<PayrollItem>>
{
    public async Task<Result<IReadOnlyList<PayrollItem>>> HandleAsync(GetPayrollsQuery query, CancellationToken ct = default)
    {
        List<PayrollPosting> postings = await db.PayrollPostings.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(p => query.Year == null || p.Year == query.Year)
            .OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).ThenByDescending(p => p.Number)
            .ToListAsync(ct);
        return Result.Success(await PayrollReads.MapAsync(db, fundContext, postings, ct));
    }
}

internal sealed class GetPayrollHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetPayrollQuery, PayrollItem>
{
    public async Task<Result<PayrollItem>> HandleAsync(GetPayrollQuery query, CancellationToken ct = default)
    {
        PayrollPosting? posting = await db.PayrollPostings.AsNoTracking().ApplyFundScope(db, fundContext).FirstOrDefaultAsync(p => p.Id == query.Id, ct);
        return posting is null
            ? Result.Failure<PayrollItem>(PayrollErrors.NotFound)
            : Result.Success((await PayrollReads.MapAsync(db, fundContext, [posting], ct))[0]);
    }
}

internal static class PayrollReads
{
    public static async Task<IReadOnlyList<PayrollItem>> MapAsync(FinanceDbContext db, IFundContext fundContext, IReadOnlyList<PayrollPosting> postings, CancellationToken ct)
    {
        Guid[] ids = [.. postings.Select(p => p.Id)];
        List<PayrollPostingLine> lines = await db.PayrollPostingLines.AsNoTracking().ApplyFundScope(fundContext)
            .Where(l => ids.Contains(l.PostingId)).OrderBy(l => l.DepartmentName).ThenBy(l => l.Id).ToListAsync(ct);
        var docs = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.PayrollPostingId != null && ids.Contains(t.PayrollPostingId.Value))
            .OrderBy(t => t.Number)
            .Select(t => new { PostingId = t.PayrollPostingId!.Value, t.Id, t.Number, t.FundId, t.Amount, t.Status, t.PayeeText })
            .ToListAsync(ct);
        var entries = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.PayrollPostingId != null && ids.Contains(e.PayrollPostingId.Value))
            .OrderBy(e => e.Number)
            .Select(e => new { PostingId = e.PayrollPostingId!.Value, e.Id, e.Number, e.FundId, e.Amount, e.Status, e.PartyText })
            .ToListAsync(ct);
        Guid[] fundIds = [.. lines.Select(l => l.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);

        return [.. postings.Select(p => new PayrollItem(
            p.Id, p.Number, p.Year, p.Month, p.NoPayroll, p.Gross, p.Insurance, p.Tax, p.Other, p.EmployerShare, p.Net, p.Status.ToString(),
            p.PostedAtUtc, p.ReversedAtUtc, p.ReverseReason,
            [.. lines.Where(l => l.PostingId == p.Id).Select(l => new PayrollLineItem(
                l.Id, l.DepartmentId, l.DepartmentName, l.Headcount, l.Gross, l.Insurance, l.Tax, l.Other, l.EmployerShare, l.Net, l.FundId,
                funds.GetValueOrDefault(l.FundId, ""), l.TransactionId))],
            [.. docs.Where(d => d.PostingId == p.Id).Select(d => new PayrollDocumentItem(d.Id, d.Number, "Payment", d.FundId, d.Amount, d.Status.ToString(), d.PayeeText))
                .Concat(entries.Where(e => e.PostingId == p.Id).Select(e => new PayrollDocumentItem(e.Id, e.Number, "Owed", e.FundId, e.Amount, e.Status.ToString(), e.PartyText)))]))];
    }
}
