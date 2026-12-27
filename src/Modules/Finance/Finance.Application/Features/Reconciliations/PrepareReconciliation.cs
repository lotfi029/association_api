using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Reconciliations;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Reconciliations;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Parties;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reconciliations;

/// <summary>The reconciliation row lock (R2): <c>SELECT … FOR UPDATE</c>, then the caller reads the entity. The first read of
/// the reconciliation in every action that changes it.</summary>
internal static class ReconciliationLock
{
    public static Task LockAsync(FinanceDbContext db, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Reconciliations\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync(ct);

    /// <summary>Lock, then read in scope (404 outside it). A count takes in every fund's money on the account, so only a caller of all the
    /// funds changes one.</summary>
    public static async Task<Reconciliation?> LockAndReadAsync(FinanceDbContext db, IFundContext fundContext, Guid id, CancellationToken ct)
    {
        if (!fundContext.HasAllFunds)
        {
            return null;
        }

        await LockAsync(db, id, ct);
        return await db.Reconciliations.ApplyFundScope(fundContext).FirstOrDefaultAsync(r => r.Id == id, ct);
    }
}

internal sealed class CreateReconciliationValidator : AbstractValidator<CreateReconciliationCommand>
{
    public CreateReconciliationValidator()
    {
        RuleFor(c => c.AccountId).NotEmpty().WithMessage("الحساب مطلوب.");
        RuleFor(c => c.Kind).NotEmpty().WithMessage("اختر النوع: جرد خزينة أو مطابقة بنك.");
        RuleFor(c => c.Notes).MaximumLength(1000).WithMessage("الملاحظات طويلة جدًا.");
    }
}

/// <summary>
/// Finance.Reconciliation.Prepare - <c>POST /api/finance/reconciliations</c>. The caller works in all the funds (403
/// <c>NeedsAllFunds</c>). The account must exist (404), be active,
/// and of the kind's type (a cash count on a cash box, a bank statement on a bank account - 409 <c>KindMismatch</c>). The
/// as-of date: not after today (N4, 400), and after the account's last approved reconciliation (409
/// <c>BeforeLastReconciled</c>) - otherwise its adjustment would fall in a locked period. One open reconciliation per account
/// (409 <c>OpenExists</c>; the partial unique index is the backstop).
/// </summary>
internal sealed class CreateReconciliationHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateReconciliationCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateReconciliationCommand command, CancellationToken ct = default)
    {
        if (!EnumInput.TryParseDefined(command.Kind, out ReconciliationKind kind))
        {
            return Result.Failure<Guid>(ReconciliationErrors.KindInvalid);
        }

        FinancialAccount? account = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.AccountId, ct);
        if (account is null)
        {
            return Result.Failure<Guid>(FinanceErrors.AccountNotFound);
        }

        if (!fundContext.HasAllFunds)
        {
            return Result.Failure<Guid>(ReconciliationErrors.NeedsAllFunds);
        }

        if (!account.IsActive)
        {
            return Result.Failure<Guid>(FinanceErrors.AccountInactive);
        }

        if (kind == ReconciliationKind.CashCount != (account.Type == AccountType.Cash))
        {
            return Result.Failure<Guid>(ReconciliationErrors.KindMismatch);
        }

        if (command.AsOfDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<Guid>(ReconciliationErrors.AsOfInFuture);
        }

        // The account is in scope; its checks are read whole, whatever fund they were made under.
        DateOnly? last = await WholeAccount.Reconciliations(db, [account.Id])
            .Where(r => r.Status == ReconciliationStatus.Approved)
            .MaxAsync(r => (DateOnly?)r.AsOfDate, ct);
        if (last is DateOnly lastDate && command.AsOfDate <= lastDate)
        {
            return Result.Failure<Guid>(ReconciliationErrors.BeforeLastReconciled);
        }

        if (await WholeAccount.Reconciliations(db, [account.Id])
                .AnyAsync(r => r.Status == ReconciliationStatus.Draft || r.Status == ReconciliationStatus.PendingApproval, ct))
        {
            return Result.Failure<Guid>(ReconciliationErrors.OpenExists);
        }

        string number = await DocumentNumbering.NextAsync(db, "rec", "REC", ct);
        Guid generalFund = await PartyAccounts.GeneralFundIdAsync(db, ct);
        Result<Reconciliation> reconciliationResult = Reconciliation.Create(number, account.Id, generalFund, kind, command.AsOfDate, command.Notes, Guid.Parse(currentUser.UserId!)).AddTo(db.Reconciliations);
        if (reconciliationResult.IsFailure)
        {
            return reconciliationResult.Error;
        }

        Reconciliation reconciliation = reconciliationResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(reconciliation.Id);
    }
}

internal sealed class SetCashCountValidator : AbstractValidator<SetCashCountCommand>
{
    public SetCashCountValidator()
    {
        RuleFor(c => c.Lines).NotNull().WithMessage("أسطر الجرد مطلوبة.")
            .Must(l => l is null || l.Count <= 50).WithMessage("عدد أسطر الجرد كبير جدًا.")
            .Must(l => l is null || l.Select(x => x.Denomination).Distinct().Count() == l.Count).WithMessage("كل فئة تُذكر مرة واحدة.");
        RuleForEach(c => c.Lines).ChildRules(line =>
        {
            line.RuleFor(x => x.Denomination).GreaterThan(0).WithMessage("الفئة يجب أن تكون أكبر من صفر.");
            line.RuleFor(x => x.Count).InclusiveBetween(0, 1_000_000).WithMessage("العدد يجب أن يكون صفرًا أو أكثر.");
        });
    }
}

/// <summary>Finance.Reconciliation.Prepare - <c>PUT /{id}/cash-count</c>: a Draft cash count's lines, replaced as a set (a
/// Draft line is not a business fact yet - the BR-007 Draft-line exception). Each denomination must be in
/// <c>Finance.CashDenominations</c> (400). <c>CountedBalance</c> = Σ denomination × count.</summary>
internal sealed class SetCashCountHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetCashCountCommand>
{
    public async Task<Result> HandleAsync(SetCashCountCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        Result state = ReconciliationDraft.Check(r, ReconciliationKind.CashCount);
        if (state.IsFailure)
        {
            return state;
        }

        string raw = await FinanceSettingsReader.GetStringAsync(db, FinanceSettingKeys.CashDenominations, "200,100,50,20,10,5,1,0.5,0.25", ct);
        HashSet<decimal> allowed = [.. raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => decimal.Parse(p, NumberStyles.Number, CultureInfo.InvariantCulture))];
        if (command.Lines.Any(l => !allowed.Contains(l.Denomination)))
        {
            return Result.Failure(ReconciliationErrors.DenominationUnknown);
        }

        await db.CashCountLines.Where(l => l.ReconciliationId == r!.Id).ExecuteDeleteAsync(ct);
        foreach (CashCountLineInput line in command.Lines)
        {
            Result<CashCountLine> cashCountLine1 = CashCountLine.Create(r!.Id, line.Denomination, line.Count).AddTo(db.CashCountLines);
            if (cashCountLine1.IsFailure)
            {
                return cashCountLine1.Error;
            }

        }

        Result setCountedBalanceResult = r!.SetCountedBalance(command.Lines.Sum(l => l.Denomination * l.Count));
        if (setCountedBalanceResult.IsFailure)
        {
            return setCountedBalanceResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetStatementBalanceValidator : AbstractValidator<SetStatementBalanceCommand>
{
    public SetStatementBalanceValidator() =>
        RuleFor(c => c.StatementBalance).InclusiveBetween(-1_000_000_000m, 1_000_000_000m).WithMessage("رصيد الكشف خارج النطاق المسموح.")
            .PrecisionScale(18, 2, true).WithMessage("رصيد الكشف يقبل منزلتين عشريتين على الأكثر.");
}

/// <summary>Finance.Reconciliation.Prepare - <c>PUT /{id}/statement-balance</c>: a Draft bank reconciliation's statement
/// balance.</summary>
internal sealed class SetStatementBalanceHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetStatementBalanceCommand>
{
    public async Task<Result> HandleAsync(SetStatementBalanceCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        Result state = ReconciliationDraft.Check(r, ReconciliationKind.BankStatement);
        if (state.IsFailure)
        {
            return state;
        }

        Result setStatementBalanceResult = r!.SetStatementBalance(command.StatementBalance);
        if (setStatementBalanceResult.IsFailure)
        {
            return setStatementBalanceResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetClearedItemsValidator : AbstractValidator<SetClearedItemsCommand>
{
    public SetClearedItemsValidator() =>
        RuleFor(c => c.LedgerEntryIds).NotNull().WithMessage("قائمة الحركات المُطابَقة مطلوبة.")
            .Must(l => l is null || l.Count <= 5000).WithMessage("عدد الحركات كبير جدًا.");
}

/// <summary>
/// Finance.Reconciliation.Prepare - <c>PUT /{id}/cleared-items</c>: the set of ledger rows this Draft bank reconciliation
/// marks cleared, replaced as a set. Every row must be a candidate - a non-Opening row of this account dated on or before
/// the as-of date (409 <c>ItemNotCandidate</c>) - and not already cleared by another reconciliation (409
/// <c>ItemAlreadyCleared</c>; the primary key on the ledger row is the backstop).
/// </summary>
internal sealed class SetClearedItemsHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetClearedItemsCommand>
{
    public async Task<Result> HandleAsync(SetClearedItemsCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        Result state = ReconciliationDraft.Check(r, ReconciliationKind.BankStatement);
        if (state.IsFailure)
        {
            return state;
        }

        Guid[] ids = [.. command.LedgerEntryIds.Distinct()];
        int candidates = await WholeAccount.Ledger(db, r!.AccountId)
            .CountAsync(e => ids.Contains(e.Id) && e.Date <= r.AsOfDate && e.EntryType != LedgerEntryType.Opening, ct);
        if (candidates != ids.Length)
        {
            return Result.Failure(ReconciliationErrors.ItemNotCandidate);
        }

        if (await ReconciliationSnapshot.ClearedElsewhere(db, r.Id).AnyAsync(id => ids.Contains(id), ct))
        {
            return Result.Failure(ReconciliationErrors.ItemAlreadyCleared);
        }

        await db.ReconciliationItems.Where(i => i.ReconciliationId == r.Id).ExecuteDeleteAsync(ct);
        foreach (Guid id in ids)
        {
            db.ReconciliationItems.Add(ReconciliationItem.Create(id, r.Id));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The shared Draft-step checks: found (404), Draft (409), the step's kind (409 <c>WrongKind</c>).</summary>
internal static class ReconciliationDraft
{
    public static Result Check(Reconciliation? r, ReconciliationKind kind)
    {
        if (r is null)
        {
            return Result.Failure(ReconciliationErrors.NotFound);
        }

        if (r.Status != ReconciliationStatus.Draft)
        {
            return Result.Failure(ReconciliationErrors.InvalidTransition);
        }

        return r.Kind == kind ? Result.Success() : Result.Failure(ReconciliationErrors.WrongKind);
    }
}
