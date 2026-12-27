using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Accounts;

/// <summary>
/// Finance.Accounts.Manage. «الخزينة الرئيسية»: the cash box a collection starts on, one per fund. An account out of scope is a
/// 404; a bank account or a stopped box is a 409 <c>Finance.MainBoxCashOnly</c>.
/// <para>Lock order: the fund's key, then the box and the one marked now, by id, as every posting takes them. The old mark is saved
/// away before the new one is written, so the unique index never sees two.</para>
/// </summary>
internal sealed class SetMainAccountHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetMainAccountCommand>
{
    public async Task<Result> HandleAsync(SetMainAccountCommand command, CancellationToken ct = default)
    {
        Guid? fundId = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.Id == command.Id).Select(a => (Guid?)a.FundId).FirstOrDefaultAsync(ct);
        if (fundId is not Guid fund)
        {
            return Result.Failure(FinanceErrors.AccountNotFound);
        }

        await MainBox.LockAsync(db, fund, ct);
        await MoneyLedgerEngine.LockMainBoxAsync(db, fund, command.Id, ct);
        List<FinancialAccount> boxes = await db.FinancialAccounts.ApplyFundScope(fundContext)
            .Where(a => a.Id == command.Id || a.FundId == fund && a.IsMain).ToListAsync(ct);
        FinancialAccount? box = boxes.Find(a => a.Id == command.Id);
        if (box is null)
        {
            return Result.Failure(FinanceErrors.AccountNotFound);
        }

        if (box.FundId != fund)
        {
            // Its fund changed after the first read: the key taken is the other fund's.
            return Result.Failure(FinanceErrors.AccountFundChanged);
        }

        if (!command.IsMain)
        {
            box.UnmarkMain();
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        foreach (FinancialAccount other in boxes.Where(a => a.Id != box.Id))
        {
            other.UnmarkMain();
        }

        await db.SaveChangesAsync(ct);
        Result marked = box.MarkMain();
        if (marked.IsFailure)
        {
            return marked;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The mark a fund gets by itself: its only active cash box is the main one.</summary>
internal static class MainBox
{
    private const ushort NamespaceTag = 0x464D; // "FM"

    /// <summary>"Which box is this fund's main one": taken before any account of the fund is locked or written.</summary>
    public static Task LockAsync(FinanceDbContext db, Guid fundId, CancellationToken ct) =>
        AdvisoryLock.AcquireXactAsync(db, [AdvisoryLockKey.For(NamespaceTag, fundId)], ct);

    /// <summary>Under <see cref="LockAsync"/>, before the box (new, or started again) is saved.</summary>
    public static async Task<Result> MarkIfOnlyAsync(FinanceDbContext db, IFundContext fundContext, FinancialAccount box, CancellationToken ct) =>
        box.Type != AccountType.Cash
        || await db.FinancialAccounts.ApplyFundScope(fundContext).AnyAsync(a =>
            a.FundId == box.FundId && a.Type == AccountType.Cash && a.IsActive && a.Id != box.Id, ct)
            ? Result.Success()
            : box.MarkMain();
}
