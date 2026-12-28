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

/// <summary>An account with what the rules need to know about it. It carries documents of any fund.</summary>
internal sealed record ResolvedAccount(Guid Id, AccountType Type, bool IsActive);

/// <summary>The fund a document stands on: the one it names, or the general fund while a Draft names none.</summary>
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
            .Select(a => new ResolvedAccount(a.Id, a.Type, a.IsActive))
            .FirstOrDefaultAsync(ct);
        return account is null ? Result.Failure<ResolvedAccount>(FinanceErrors.AccountNotFound) : Result.Success(account);
    }

    /// <summary>Everything an income or an expense must satisfy, in the response order: date (400) → account (404/409) → fund (404/409) →
    /// category (404/409) → payment method (409) → source/payee (404).</summary>
    public static Task<Result<DocumentPlace>> CheckIncomeOrExpenseAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid fundId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, CancellationToken ct) =>
        CheckGivenAsync(
            db, fundContext, timeProvider, refs, type, date, accountId, fundId, categoryId, method, sourceSupplierId, payeeSupplierId, payeeFamilyId,
            allowReservedCategory, complete: true, ct);

    /// <summary>
    /// «حفظ كمسودة»: the same rules on what the Draft already has - a missing account or category is no error, submit asks for it.
    /// With no <paramref name="fundId"/> it waits on the general fund (<see cref="PlaceAsync"/>); the payment method is checked once there
    /// is an account.
    /// </summary>
    public static Task<Result<DocumentPlace>> CheckDraftAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid? fundId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, CancellationToken ct) =>
        CheckGivenAsync(
            db, fundContext, timeProvider, refs, type, date, accountId, fundId, categoryId, method, sourceSupplierId, payeeSupplierId, payeeFamilyId,
            allowReservedCategory, complete: false, ct);

    /// <summary>The fund a document stands on, active and in scope (404): <paramref name="fundId"/>, else the general fund, where a
    /// Draft waits until somebody picks one. A caller who may not use the general fund must pick theirs (409
    /// <c>Finance.FundRequired</c>).</summary>
    public static async Task<Result<DocumentPlace>> PlaceAsync(FinanceDbContext db, IFundContext fundContext, Guid? fundId, CancellationToken ct)
    {
        var fund = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => fundId == null ? f.IsSystem && f.Kind == FundKind.General : f.Id == fundId)
            .OrderBy(f => f.CreatedAtUtc).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.Kind, f.IsActive }).FirstOrDefaultAsync(ct);
        if (fund is null)
        {
            return Result.Failure<DocumentPlace>(fundId is null ? TransactionErrors.FundRequired : FinanceErrors.FundNotFound);
        }

        return fund.IsActive
            ? Result.Success(new DocumentPlace(fund.Id, fund.Kind))
            : Result.Failure<DocumentPlace>(FinanceErrors.FundInactive);
    }

    private static async Task<Result<DocumentPlace>> CheckGivenAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, TransactionRefs refs,
        TransactionType type, DateOnly date, Guid? accountId, Guid? fundId, Guid? categoryId, PaymentMethod? method,
        Guid? sourceSupplierId, Guid? payeeSupplierId, Guid? payeeFamilyId,
        bool allowReservedCategory, bool complete, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<DocumentPlace>(FinanceErrors.FutureDate);
        }

        ResolvedAccount? account = null;
        if (accountId is Guid accId)
        {
            Result<ResolvedAccount> resolved = await ResolveAccountAsync(db, fundContext, accId, ct);
            if (resolved.IsFailure)
            {
                return Result.Failure<DocumentPlace>(resolved.Error);
            }

            account = resolved.Value!;
            if (!account.IsActive)
            {
                return Result.Failure<DocumentPlace>(FinanceErrors.AccountInactive);
            }
        }
        else if (complete)
        {
            return Result.Failure<DocumentPlace>(TransactionErrors.AccountRequired);
        }

        Result<DocumentPlace> place = await PlaceAsync(db, fundContext, fundId, ct);
        if (place.IsFailure)
        {
            return place;
        }

        if (categoryId is Guid catId)
        {
            Result category = await CheckCategoryAsync(db, type, catId, place.Value!.FundKind, allowReservedCategory, ct);
            if (category.IsFailure)
            {
                return Result.Failure<DocumentPlace>(category.Error);
            }
        }
        else if (complete)
        {
            return Result.Failure<DocumentPlace>(TransactionErrors.CategoryRequired);
        }

        if (account is not null)
        {
            Result methodCheck = CheckPaymentMethod(method, account.Type);
            if (methodCheck.IsFailure)
            {
                return Result.Failure<DocumentPlace>(methodCheck.Error);
            }
        }

        Guid[] suppliers = [.. new[] { sourceSupplierId, payeeSupplierId }.OfType<Guid>()];
        if (suppliers.Length > 0 && (await refs.Suppliers.GetAsync(suppliers, ct)).Count != suppliers.Distinct().Count())
        {
            return Result.Failure<DocumentPlace>(TransactionErrors.SupplierNotFound);
        }

        // BS-A4: a payee beneficiary goes through the link guard - it exists (404), it is active (409
        // Finance.BeneficiaryInactive, at create, edit and submit alike), and a concurrent delete can't slip in.
        if (payeeFamilyId is Guid beneficiary)
        {
            switch (await FamilyLinkGuard.CheckAsync(db, refs.Beneficiaries, beneficiary, ct))
            {
                case FamilyLinkState.NotFound:
                    return Result.Failure<DocumentPlace>(TransactionErrors.BeneficiaryNotFound);
                case FamilyLinkState.Inactive:
                    return Result.Failure<DocumentPlace>(TransactionErrors.BeneficiaryInactive);
            }
        }

        return place;
    }

    private static async Task<Result> CheckCategoryAsync(
        FinanceDbContext db, TransactionType type, Guid categoryId, FundKind fundKind, bool allowReserved, CancellationToken ct)
    {
        TransactionCategory? category = await db.TransactionCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Result.Failure(FinanceErrors.CategoryNotFound);
        }

        CategoryDirection expected = type == TransactionType.Income ? CategoryDirection.Income : CategoryDirection.Expense;
        if (!category.IsActive || category.Direction != expected || !CategoryRules.Fits(category.AppliesTo, fundKind))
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
