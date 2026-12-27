using Beneficiaries.Contracts;
using BuildingBlocks;
using Finance.Application.Features.Lookups;
using Finance.Contracts;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>The other modules' directories a money document's references are checked through (plan §3, Contracts only).</summary>
internal sealed record TransactionRefs(
    ISupplierDirectory Suppliers, IFamilyDirectory Beneficiaries);

/// <summary>An account in scope with what the rules need to know about it and its fund.</summary>
internal sealed record ResolvedAccount(Guid Id, Guid FundId, FundKind FundKind, AccountType Type, bool IsActive, bool FundIsActive);

/// <summary>The fund a document stands on: its account's, or the one a Draft with no account waits on.</summary>
internal sealed record DocumentPlace(Guid FundId, FundKind FundKind);

/// <summary>
/// The rules of a money document, in one place (plan §2 Submit + "Kitchen dimension" + D-FIN-22). Run at create and edit
/// (so a bad draft is refused early) and again at submit, where the amount and the balance reservation are added. The
/// approval re-checks what can change after submit (active account/fund, period lock, the balance itself) under the locks.
/// </summary>
internal static class TransactionRules
{
    /// <summary>System categories that only the system uses: «كفالات» (payments go through the sponsorship), the two
    /// «تسوية فرق» (reconciliation adjustments) and (rev. 2, D-21) «إعفاءات وديون معدومة» (entries only).</summary>
    public static readonly string[] ReservedCodes =
    [
        TransactionCategory.SystemCodes.Sponsorships,
        TransactionCategory.SystemCodes.SponsorshipPayouts,
        TransactionCategory.SystemCodes.ReconciliationGain,
        TransactionCategory.SystemCodes.ReconciliationLoss,
        TransactionCategory.SystemCodes.WriteOff,
    ];

    /// <summary>Rev. 2 (D-R2-9): the category kinds only the system path uses - a loan payout, a loan repayment, a
    /// settlement of an open amount. A manual document with one gets 409 <c>Finance.SystemCategory</c>.</summary>
    public static readonly CategoryKind[] SystemOnlyKinds = [CategoryKind.LoanPayout, CategoryKind.LoanRepayment, CategoryKind.Settlement];

    /// <summary>A document whose category is checked on its system path: a system draft, a loan
    /// payout or collection, a settlement, a payroll net-pay expense.</summary>
    public static bool UsesSystemPath(FinancialTransaction doc) =>
        doc.IsSystemGenerated || doc.LoanId is not null || doc.SettlesEntryId is not null
        || doc.PayrollPostingId is not null;

    public static async Task<Result<ResolvedAccount>> ResolveAccountAsync(FinanceDbContext db, IFundContext fundContext, Guid accountId, CancellationToken ct)
    {
        ResolvedAccount? account = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.Id == accountId)
            .Join(db.Funds, a => a.FundId, f => f.Id, (a, f) => new ResolvedAccount(a.Id, a.FundId, f.Kind, a.Type, a.IsActive, f.IsActive))
            .FirstOrDefaultAsync(ct);
        return account is null ? Result.Failure<ResolvedAccount>(FinanceErrors.AccountNotFound) : Result.Success(account);
    }

    /// <summary>Everything an income or an expense must satisfy, in the response order: date (400) → account (404/409) →
    /// category (404/409) → payment method (409) → source/payee (404).</summary>
    public static async Task<Result<ResolvedAccount>> CheckIncomeOrExpenseAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, CancellationToken ct)
    {
        Result<ResolvedAccount?> checkd = await CheckGivenAsync(
            db, fundContext, timeProvider, refs, type, date, accountId, categoryId, method, sourceSupplierId, payeeSupplierId, payeeFamilyId,
            allowReservedCategory, complete: true, ct);
        return checkd.IsFailure ? Result.Failure<ResolvedAccount>(checkd.Error) : Result.Success(checkd.Value!);
    }

    /// <summary>
    /// «حفظ كمسودة»: the same rules on what the Draft already has - a missing account or category is no error, submit asks for it.
    /// Its fund is the account's; with no account it waits on <paramref name="waitingFundId"/> (<see cref="WaitingFundAsync"/>), and
    /// what depends on the account (the category's fund kind, the payment method) is checked once there is one.
    /// </summary>
    public static async Task<Result<DocumentPlace>> CheckDraftAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid? waitingFundId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, CancellationToken ct)
    {
        Result<ResolvedAccount?> checkd = await CheckGivenAsync(
            db, fundContext, timeProvider, refs, type, date, accountId, categoryId, method, sourceSupplierId, payeeSupplierId, payeeFamilyId,
            allowReservedCategory, complete: false, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<DocumentPlace>(checkd.Error);
        }

        return checkd.Value is ResolvedAccount account
            ? Result.Success(new DocumentPlace(account.FundId, account.FundKind))
            : await WaitingFundAsync(db, fundContext, waitingFundId, ct);
    }

    /// <summary>Where a Draft with no account waits: <paramref name="fundId"/> (its present fund, its entry's or its loan's), else the
    /// general fund. A caller who may not use that fund must choose the account first (409 <c>Finance.AccountRequired</c>).</summary>
    public static async Task<Result<DocumentPlace>> WaitingFundAsync(FinanceDbContext db, IFundContext fundContext, Guid? fundId, CancellationToken ct)
    {
        var fund = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => fundId == null ? f.IsSystem && f.Kind == FundKind.General : f.Id == fundId)
            .OrderBy(f => f.CreatedAtUtc).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.Kind, f.IsActive }).FirstOrDefaultAsync(ct);
        if (fund is null)
        {
            return Result.Failure<DocumentPlace>(TransactionErrors.AccountRequired);
        }

        return fund.IsActive
            ? Result.Success(new DocumentPlace(fund.Id, fund.Kind))
            : Result.Failure<DocumentPlace>(FinanceErrors.FundInactive);
    }

    private static async Task<Result<ResolvedAccount?>> CheckGivenAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, bool complete, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<ResolvedAccount?>(FinanceErrors.FutureDate);
        }

        ResolvedAccount? account = null;
        if (accountId is Guid accId)
        {
            Result<ResolvedAccount> resolved = await ResolveAccountAsync(db, fundContext, accId, ct);
            if (resolved.IsFailure)
            {
                return Result.Failure<ResolvedAccount?>(resolved.Error);
            }

            account = resolved.Value!;
            if (!account.IsActive)
            {
                return Result.Failure<ResolvedAccount?>(FinanceErrors.AccountInactive);
            }

            if (!account.FundIsActive)
            {
                return Result.Failure<ResolvedAccount?>(FinanceErrors.FundInactive);
            }
        }
        else if (complete)
        {
            return Result.Failure<ResolvedAccount?>(TransactionErrors.AccountRequired);
        }

        if (categoryId is Guid catId)
        {
            Result category = await CheckCategoryAsync(db, type, catId, account?.FundKind, allowReservedCategory, ct);
            if (category.IsFailure)
            {
                return Result.Failure<ResolvedAccount?>(category.Error);
            }
        }
        else if (complete)
        {
            return Result.Failure<ResolvedAccount?>(TransactionErrors.CategoryRequired);
        }

        if (account is not null)
        {
            Result methodCheck = CheckPaymentMethod(method, account.Type);
            if (methodCheck.IsFailure)
            {
                return Result.Failure<ResolvedAccount?>(methodCheck.Error);
            }
        }

        Guid[] suppliers = [.. new[] { sourceSupplierId, payeeSupplierId }.OfType<Guid>()];
        if (suppliers.Length > 0 && (await refs.Suppliers.GetAsync(suppliers, ct)).Count != suppliers.Distinct().Count())
        {
            return Result.Failure<ResolvedAccount?>(TransactionErrors.SupplierNotFound);
        }

        // BS-A4: a payee beneficiary goes through the link guard - it exists (404), it is active (409
        // Finance.BeneficiaryInactive, at create, edit and submit alike), and a concurrent delete can't slip in.
        if (payeeFamilyId is Guid beneficiary)
        {
            switch (await FamilyLinkGuard.CheckAsync(db, refs.Beneficiaries, beneficiary, ct))
            {
                case FamilyLinkState.NotFound:
                    return Result.Failure<ResolvedAccount?>(TransactionErrors.BeneficiaryNotFound);
                case FamilyLinkState.Inactive:
                    return Result.Failure<ResolvedAccount?>(TransactionErrors.BeneficiaryInactive);
            }
        }

        return Result.Success(account);
    }

    private static async Task<Result> CheckCategoryAsync(
        FinanceDbContext db, TransactionType type, Guid categoryId, FundKind? fundKind, bool allowReserved, CancellationToken ct)
    {
        TransactionCategory? category = await db.TransactionCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Result.Failure(FinanceErrors.CategoryNotFound);
        }

        CategoryDirection expected = type == TransactionType.Income ? CategoryDirection.Income : CategoryDirection.Expense;
        if (!category.IsActive || category.Direction != expected || fundKind is FundKind kind && !CategoryRules.Fits(category.AppliesTo, kind))
        {
            return Result.Failure(TransactionErrors.CategoryMismatch);
        }

        if (!allowReserved && ReservedCodes.Contains(category.Code))
        {
            return Result.Failure(TransactionErrors.CategoryReserved);
        }

        return !allowReserved && SystemOnlyKinds.Contains(category.Kind)
            ? Result.Failure(FinanceErrors.SystemCategory)
            : Result.Success();
    }

    /// <summary>D-FIN-22: Cash needs a cash account; BankTransfer, Cheque and Card need a bank account; MobileWallet (and
    /// no method) either.</summary>
    public static Result CheckPaymentMethod(PaymentMethod? method, AccountType accountType) => method switch
    {
        PaymentMethod.Cash when accountType != AccountType.Cash => Result.Failure(TransactionErrors.PaymentMethodMismatch),
        PaymentMethod.BankTransfer or PaymentMethod.Cheque or PaymentMethod.Card when accountType != AccountType.Bank =>
            Result.Failure(TransactionErrors.PaymentMethodMismatch),
        _ => Result.Success(),
    };

#pragma warning disable AMS0002 // org-wide on ONE account the caller already scope-checked: a pending outflow from another fund (a transfer reversal) must still count
    /// <summary>
    /// Plan §2 Submit (FR-17's early warning): the sum of what the OTHER PendingApproval documents will take out of
    /// <paramref name="accountId"/> - expenses, transfers out, negative adjustments and the outflow side of pending
    /// reversals (R3: a pending reversal counts in everyone else's reservation, though creating one is exempt). The approval's
    /// conditional update stays the definitive check.
    /// </summary>
    public static async Task<decimal> PendingOutflowAsync(FinanceDbContext db, Guid accountId, Guid excludeId, CancellationToken ct)
    {
        List<FinancialTransaction> pending = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.PendingApproval && t.Id != excludeId
                && (t.AccountId == accountId || t.FromAccountId == accountId || t.ToAccountId == accountId))
            .ToListAsync(ct);

        Guid[] originalIds = [.. pending.Where(t => t.ReversesTransactionId is not null).Select(t => t.ReversesTransactionId!.Value)];
        Dictionary<Guid, FinancialTransaction> originals = originalIds.Length == 0
            ? []
            : await db.FinancialTransactions.AsNoTracking().Where(t => originalIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);

        return pending.Sum(t => TransactionPostings.OutflowFrom(
            t, t.ReversesTransactionId is Guid o ? originals[o] : null, accountId));
    }
#pragma warning restore AMS0002
}
