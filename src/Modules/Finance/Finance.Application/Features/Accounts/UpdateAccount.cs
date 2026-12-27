using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Contracts.Funds;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Parties;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Accounts;

internal sealed class UpdateAccountValidator : AbstractValidator<UpdateAccountCommand>
{
    public UpdateAccountValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.FundId).NotEmpty();
        AccountRules.Common(this, c => c.BankName, c => c.BankBranch, c => c.AccountNumber, c => c.Iban, c => c.OpeningBalance, c => c.Notes);
    }
}

/// <summary>
/// Finance.Accounts.Manage. Edits the account's own fields; the type never changes.
/// <list type="bullet">
/// <item><b>Fund (D-FIN-9):</b> changes only while nothing references the account - no ledger row, no document, no
/// reconciliation (409 <c>Finance.AccountFundLocked</c>); the new fund must be in scope and active.</item>
/// <item><b>Opening balance (plan F2):</b> changes only while the account has no ledger row but its Opening ones (409
/// <c>Finance.OpeningBalanceLocked</c>); the difference is posted as a delta <c>Opening</c> row through the engine. The
/// opening date changes only while the account has no ledger row at all.</item>
/// </list>
/// Every field change is saved before the engine runs (R6: the tracked account is never touched after a post).
/// </summary>
internal sealed class UpdateAccountHandler(
    FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateAccountCommand>
{
    public async Task<Result> HandleAsync(UpdateAccountCommand command, CancellationToken ct = default)
    {
        // RV5 (FIN-F2/F5): the account row first (FOR UPDATE), read after - so the "is it referenced / moved /
        // reconciled" checks below and the change itself are serialised with approvals and postings on this account
        // (they lock the same row) and with documents being saved on it. An out-of-scope id is locked for nothing and still
        // answers 404.
        await MoneyLedgerEngine.LockAccountForEditAsync(db, command.Id, ct);
        FinancialAccount? account = await db.FinancialAccounts.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (account is null)
        {
            return Result.Failure(FinanceErrors.AccountNotFound);
        }

        if (account.Type == AccountType.Bank && (string.IsNullOrWhiteSpace(command.BankName) || string.IsNullOrWhiteSpace(command.AccountNumber)))
        {
            return Result.Failure(FinanceErrors.BankFieldsRequired);
        }

        bool hasLedger = await db.MoneyLedger.AnyAsync(l => l.AccountId == account.Id, ct);
        bool hasMovements = await db.MoneyLedger.AnyAsync(l => l.AccountId == account.Id && l.EntryType != LedgerEntryType.Opening, ct);

        if (command.FundId != account.FundId)
        {
            bool referenced = hasLedger
                || await db.FinancialTransactions.AnyAsync(t => t.AccountId == account.Id || t.FromAccountId == account.Id || t.ToAccountId == account.Id, ct)
                || await db.Reconciliations.AnyAsync(r => r.AccountId == account.Id, ct);
            if (referenced)
            {
                return Result.Failure(FinanceErrors.AccountFundLocked);
            }

            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, command.FundId, ct);
            if (scope.IsFailure)
            {
                return scope;
            }

            if (!await db.Funds.AnyAsync(f => f.Id == command.FundId && f.IsActive, ct))
            {
                return Result.Failure(FinanceErrors.FundInactive);
            }

            Result changeFundResult = account.ChangeFund(command.FundId);
            if (changeFundResult.IsFailure)
            {
                return changeFundResult.Error;
            }

        }

        decimal delta = command.OpeningBalance - account.OpeningBalance;
        if (command.OpeningDate != account.OpeningDate)
        {
            if (hasLedger)
            {
                return Result.Failure(FinanceErrors.OpeningBalanceLocked);
            }

            if (command.OpeningDate > OrganizationCalendar.Today(timeProvider))
            {
                return Result.Failure(FinanceErrors.FutureDate);
            }
        }

        if (delta != 0 && hasMovements)
        {
            return Result.Failure(FinanceErrors.OpeningBalanceLocked);
        }

        // A stopped fund is at zero and may still have active accounts (SetFundActive): no opening money is posted into it.
        if (delta != 0 && !await db.Funds.AnyAsync(f => f.Id == account.FundId && f.IsActive, ct))
        {
            return Result.Failure(FinanceErrors.FundInactive);
        }

        // RV5 (FIN-F2): an opening-balance or opening-date change posts into the account's opening period - refused once
        // any reconciliation of the account is approved (D-FIN-18: an approved reconciliation stays true). Before, a
        // count approved with no adjustment left hasMovements false, and the edit silently rewrote the counted period.
        if ((delta != 0 || command.OpeningDate != account.OpeningDate)
            && await db.Reconciliations.AnyAsync(r => r.AccountId == account.Id && r.Status == ReconciliationStatus.Approved, ct))
        {
            return Result.Failure(TransactionErrors.PeriodReconciled);
        }

        Guid? custodian = account.Type == AccountType.Cash ? command.CustodianEmployeeId : null;
        if (custodian is Guid custodianId && custodianId != account.CustodianEmployeeId && (await employees.GetAsync([custodianId], ct)).Count == 0)
        {
            return Result.Failure(FinanceErrors.CustodianNotFound);
        }

        Result updateResult = account.Update(command.NameAr.Trim(), command.BankName, command.BankBranch, command.AccountNumber, command.Iban, custodian, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        Result setOpeningResult = account.SetOpening(command.OpeningBalance, command.OpeningDate);
        if (setOpeningResult.IsFailure)
        {
            return setOpeningResult.Error;
        }

        await db.SaveChangesAsync(ct);

        if (delta != 0)
        {
            Result posted = await MoneyLedgerEngine.PostAsync(
                db, [new Posting(account.Id, account.FundId, delta, LedgerEntryType.Opening, null, command.OpeningDate, null)],
                Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
            if (posted.IsFailure)
            {
                return posted;
            }

            await PartyLedgerWriter.StageOpeningAsync(
                db, account.FundId, delta, command.OpeningDate, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}

/// <summary>
/// Finance.Accounts.Manage (plan route <c>POST /accounts/{id}/status</c>). Deactivating needs a zero balance and no open
/// document or reconciliation on the account (409 <c>Finance.AccountNotEmpty</c>, plan §2); activating needs an active fund. A stopped box
/// is no longer the main one; the fund's only active box becomes it.
/// </summary>
internal sealed class SetAccountActiveHandler(FinanceDbContext db, IFundContext fundContext, IAccountDirectory accounts) : ICommandHandler<SetAccountActiveCommand>
{
    public async Task<Result> HandleAsync(SetAccountActiveCommand command, CancellationToken ct = default)
    {
        FinancialAccount? account = await db.FinancialAccounts.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (account is null)
        {
            return Result.Failure(FinanceErrors.AccountNotFound);
        }

        if (command.IsActive)
        {
            if (!await db.Funds.AnyAsync(f => f.Id == account.FundId && f.IsActive, ct))
            {
                return Result.Failure(FinanceErrors.FundInactive);
            }

            await MainBox.LockAsync(db, account.FundId, ct);
            account.Activate();
            Result main = await MainBox.MarkIfOnlyAsync(db, fundContext, account, ct);
            if (main.IsFailure)
            {
                return main;
            }
        }
        else
        {
            if (account.IsActive && (await accounts.GetNeedsDefaultAsync(ct))?.Id == account.Id)
            {
                return Result.Failure(FinanceErrors.AccountNeedsDefault);
            }

            bool openDocuments = await db.FinancialTransactions.AnyAsync(t =>
                (t.AccountId == account.Id || t.FromAccountId == account.Id || t.ToAccountId == account.Id)
                && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval), ct)
                || await db.Reconciliations.AnyAsync(r => r.AccountId == account.Id
                    && (r.Status == ReconciliationStatus.Draft || r.Status == ReconciliationStatus.PendingApproval), ct);
            if (account.Balance != 0 || openDocuments)
            {
                return Result.Failure(FinanceErrors.AccountNotEmpty);
            }

            account.Deactivate();

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
