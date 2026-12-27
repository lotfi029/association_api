using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Parties;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Parties;

internal sealed class MovePocketValidator : AbstractValidator<MovePocketCommand>
{
    public MovePocketValidator()
    {
        RuleFor(x => x.PartyAccountId).NotEmpty().WithMessage("اختر حساب الكفيل.");
        RuleFor(x => x.FromFundId).NotEmpty().WithMessage("اختر صندوق المصدر.");
        RuleFor(x => x.ToFundId).NotEmpty().WithMessage("اختر صندوق الوجهة.");
        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("المبلغ يجب أن يكون أكبر من صفر.")
            .LessThanOrEqualTo(PartyPocketLimit.MaxLimit).WithMessage("المبلغ أكبر من المسموح.")
            .PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
    }
}

/// <summary>
/// PTY decision «نقل بين الجيوب» (<c>Finance.PartyAccounts.Move</c>): money of ONE sponsor moves from one pocket to another
/// (a sponsorship pocket or his free pocket «رصيد حر»), never to another sponsor, with no reason. Same fund = two Move rows
/// in <c>PartyLedger</c>, no money document; another fund = a transfer between the two funds' accounts, posted at once with
/// its party lines (the cash follows the money). Lock order: pocket keys (sorted, both funds) → accounts. More than the
/// pocket can give (posted − what live Finance documents already count on) → 409 <c>Party.PocketInsufficient</c> with the
/// available amount (<c>available</c> on the problem). A pocket's spending cap does not apply to a move (recorded).
/// </summary>
internal sealed class MovePocketHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, ISponsorPocketDirectory pockets) : ICommandHandler<MovePocketCommand, PocketMoveResult>
{
    public async Task<Result<PocketMoveResult>> HandleAsync(MovePocketCommand c, CancellationToken ct)
    {
        if (c.FromFundId == c.ToFundId && c.FromSponsorshipId == c.ToSponsorshipId)
        {
            return PartyErrors.MoveSamePocket;
        }

        foreach (Guid fundId in new[] { c.FromFundId, c.ToFundId }.Distinct())
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        // A program's money leaves its pocket with a reason, and a move carries none: a transfer between funds does.
        if (c.FromFundId != c.ToFundId
            && await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.Id == c.FromFundId && f.ParentFundId != null, ct))
        {
            return FinanceErrors.PocketReasonRequired;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly date = c.Date ?? today;
        if (date > today)
        {
            return FinanceErrors.FutureDate;
        }

        long[] keys = new[] { c.FromFundId, c.ToFundId }.Distinct()
            .Select(f => PartyLocks.PocketKey(c.PartyAccountId, f)).Order().ToArray();
        await AdvisoryLock.AcquireXactAsync(db, keys, ct);

        PartyAccount? account = await db.PartyAccounts.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(a => a.Id == c.PartyAccountId, ct);
        if (account is null)
        {
            return PartyErrors.NotFound;
        }

        Result usable = PartyMoveRules.CheckSponsor(account);
        if (usable.IsFailure)
        {
            return usable.Error;
        }

        Result owned = await PartyMoveRules.CheckPocketsAsync(
            pockets, account.PartyId!.Value, [(c.FromFundId, c.FromSponsorshipId), (c.ToFundId, c.ToSponsorshipId)], ct);
        if (owned.IsFailure)
        {
            return owned.Error;
        }

        decimal available = await PartyPockets.AvailableAsync(
            db, account.Id, account.PartyType, account.PartyId, c.FromFundId, c.FromSponsorshipId, ct);
        if (c.Amount > available)
        {
            return PartyErrors.PocketInsufficient with
            {
                Extensions = new Dictionary<string, object?> { ["available"] = Math.Max(available, 0m) },
            };
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var moveId = Guid.CreateVersion7();
        Guid? transferId = null;
        string? transferNumber = null;

        if (c.FromFundId == c.ToFundId)
        {
            PartyLedgerWriter.StageMove(
                db, account.Id, c.FromFundId, c.FromSponsorshipId, c.ToSponsorshipId, c.Amount, date, moveId, employeeId, nowUtc);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            Result<FinancialTransaction> posted = await PostCrossFundAsync(c, account, date, moveId, employeeId, nowUtc, ct);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            transferId = posted.Value!.Id;
            transferNumber = posted.Value!.Number;
        }

        decimal from = await PartyPockets.PostedAsync(db, account.Id, c.FromFundId, c.FromSponsorshipId, ct);
        decimal to = await PartyPockets.PostedAsync(db, account.Id, c.ToFundId, c.ToSponsorshipId, ct);
        return new PocketMoveResult(moveId, transferId, transferNumber, from, to);
    }

    private async Task<Result<FinancialTransaction>> PostCrossFundAsync(
        MovePocketCommand c, PartyAccount account, DateOnly date, Guid moveId, Guid employeeId, DateTime nowUtc, CancellationToken ct)
    {
        // The money changes its fund where it is; two accounts only when the user moves the cash too.
        Guid? fromAccount = c.FromAccountId ?? c.ToAccountId ?? await PartyMoveRules.AccountOfAsync(db, fundContext, c.FromFundId, ct);
        Guid? toAccount = c.ToAccountId ?? fromAccount;
        bool inPlace = fromAccount == toAccount;
        Result<DocumentPlace> to = await TransactionRules.PlaceAsync(db, fundContext, c.ToFundId, ct);
        if (to.IsFailure)
        {
            return to.Error;
        }

        Result<DocumentPlace> from = inPlace
            ? await FundTransferRules.CheckAsync(db, fundContext, timeProvider, date, fromAccount, c.FromFundId, c.ToFundId, complete: true, ct)
            : await TransferRules.CheckAsync(db, fundContext, timeProvider, date, fromAccount, toAccount, c.FromFundId, complete: true, ct);
        if (from.IsFailure)
        {
            return from.Error;
        }

        // The handler checked both funds before the pocket keys; named again here because this method writes the
        // transfer (AMS0002 checks per method - the F3 rule).
        foreach (Guid fundId in new[] { c.FromFundId, c.ToFundId })
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        const string Notes = "نقل بين جيوب الكفيل";
        FundKind kind = from.Value!.FundKind;
        Result<FinancialTransaction> created = (inPlace
            ? FinancialTransaction.NewFundTransfer(
                await DocumentNumbering.NextAsync(db, "ftr", "FTR", ct), date, c.Amount, fromAccount, c.FromFundId, kind, c.ToFundId, null, Notes,
                employeeId, TransactionSource.Manual)
            : FinancialTransaction.NewTransfer(
                await DocumentNumbering.NextAsync(db, "trf", "TRF", ct), date, c.Amount, fromAccount, c.FromFundId, kind, toAccount, c.ToFundId, null,
                null, Notes, employeeId)).AddTo(db.FinancialTransactions);
        if (created.IsFailure)
        {
            return created.Error;
        }

        FinancialTransaction doc = created.Value!;
        Result marked = doc.SetPartyMove(moveId);
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        foreach ((Guid fundId, Guid? sponsorshipId, PartyDirection direction) in new[]
                 {
                     (c.FromFundId, c.FromSponsorshipId, PartyDirection.Out),
                     (c.ToFundId, c.ToSponsorshipId, PartyDirection.In),
                 })
        {
            Result<TransactionPartyLine> line = TransactionPartyLine.Create(
                doc.Id, PartyType.Sponsor, account.PartyId, fundId, sponsorshipId, direction, c.Amount, PartyLedgerKind.Move,
                null, null, null, null);
            if (line.IsFailure)
            {
                return line.Error;
            }

            db.TransactionPartyLines.Add(line.Value!);
        }

        // The posting reads the document's party lines from the database: save them first (the move's own lines are the
        // only ones on this new transfer, so the "available" check above already excluded nothing of its own).
        await db.SaveChangesAsync(ct);

        Result submitted = doc.Submit(employeeId, nowUtc);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        Result<FinancialTransaction> posted = await TransactionApproval.ApproveAsync(
            db, fundContext, doc.Id, employeeId, nowUtc, ct, ownedDocument: doc, suppliers: suppliers);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        await db.SaveChangesAsync(ct);
        return doc;
    }
}

internal sealed class SetFreeFundValidator : AbstractValidator<SetFreeFundCommand>
{
    public SetFreeFundValidator()
    {
        RuleFor(x => x.PartyAccountId).NotEmpty().WithMessage("اختر حساب الكفيل.");
        RuleFor(x => x.FundId).NotEmpty().WithMessage("اختر الصندوق.");
    }
}

/// <summary>Moves a sponsor's free pocket «رصيد حر» to another fund - only while the current free pocket is empty
/// (409 <c>Party.FreeFundNotEmpty</c>; move its money first). The new fund must be active and in scope.</summary>
internal sealed class SetFreeFundHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFreeFundCommand>
{
    public async Task<Result> HandleAsync(SetFreeFundCommand command, CancellationToken ct)
    {
        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, command.FundId, ct);
        if (inScope.IsFailure)
        {
            return inScope;
        }

        bool active = await db.Funds.AsNoTracking().AnyAsync(f => f.Id == command.FundId && f.IsActive, ct);
        if (!active)
        {
            return FinanceErrors.FundInactive;
        }

        PartyAccount? account = await db.PartyAccounts.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(a => a.Id == command.PartyAccountId, ct);
        if (account is null)
        {
            return PartyErrors.NotFound;
        }

        if (account.FreeFundId == command.FundId)
        {
            return Result.Success();
        }

        await AdvisoryLock.AcquireXactAsync(db, [PartyLocks.PocketKey(account.Id, account.FreeFundId)], ct);
        decimal free = await PartyPockets.PostedAsync(db, account.Id, account.FreeFundId, null, ct);
        if (free != 0)
        {
            return PartyErrors.FreeFundNotEmpty;
        }

        Result set = account.SetFreeFund(command.FundId);
        if (set.IsFailure)
        {
            return set;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Closes a sponsor's or family's party account - only when every pocket is zero (409 <c>Party.NotZero</c>).
/// The association account never closes. Nothing is deleted (BR-007); a later payment or donation reopens it.</summary>
internal sealed class ClosePartyAccountHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<ClosePartyAccountCommand>
{
    public async Task<Result> HandleAsync(ClosePartyAccountCommand command, CancellationToken ct)
    {
        // The key comes from an untracked read; the tracked row is read only after the account key and the row lock (the
        // lock-read rule) - a reversal reopening the account takes the same key (PartyLedgerWriter).
        var key = await db.PartyAccounts.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(a => a.Id == command.PartyAccountId)
            .Select(a => new { a.PartyType, a.PartyId, a.FreeFundId })
            .FirstOrDefaultAsync(ct);
        if (key is null)
        {
            return PartyErrors.NotFound;
        }

        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, key.FreeFundId, ct);
        if (inScope.IsFailure)
        {
            return inScope;
        }

        await AdvisoryLock.AcquireXactAsync(db, [PartyLocks.AccountKey((byte)key.PartyType, key.PartyId)], ct);
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"PartyAccounts\" WHERE \"Id\" = {command.PartyAccountId} FOR UPDATE")
            .ToListAsync(ct);
        PartyAccount account = await db.PartyAccounts.ApplyFundScope(db, fundContext).FirstAsync(a => a.Id == command.PartyAccountId, ct);
        IReadOnlyList<PocketBalance> all = await PartyPockets.AllAsync(db, account.Id, ct);
        if (all.Any(p => p.Posted != 0))
        {
            return PartyErrors.NotZero;
        }

        return await Saved(account.Close(), ct);
    }

    private async Task<Result> Saved(Result result, CancellationToken ct)
    {
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The shared checks of the move commands.</summary>
internal static class PartyMoveRules
{
    /// <summary>A move is a sponsor's own money between his pockets. Rule 10: an INACTIVE sponsor may still move (and so
    /// empty his pockets and close the account) - only new money in or out is refused for him; a closed account may not.</summary>
    public static Result CheckSponsor(PartyAccount account)
    {
        if (account.PartyType != PartyType.Sponsor || account.PartyId is null)
        {
            return PartyErrors.NotSponsor;
        }

        return account.Status == PartyStatus.Closed ? PartyErrors.AccountClosed : Result.Success();
    }

    /// <summary>Every named sponsorship must be this sponsor's and live in the pocket's fund.</summary>
    public static async Task<Result> CheckPocketsAsync(
        ISponsorPocketDirectory directory, Guid supplierId, IReadOnlyList<(Guid FundId, Guid? SponsorshipId)> named, CancellationToken ct)
    {
        Guid[] ids = named.Where(p => p.SponsorshipId is not null).Select(p => p.SponsorshipId!.Value).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return Result.Success();
        }

        var refs = (await directory.GetAsync(ids, ct)).ToDictionary(r => r.SponsorshipId);
        foreach ((Guid fundId, Guid? sponsorshipId) in named)
        {
            if (sponsorshipId is not { } id)
            {
                continue;
            }

            if (!refs.TryGetValue(id, out SponsorPocketRef? r) || r.SupplierId != supplierId)
            {
                return PartyErrors.MoveOtherParty;
            }

            if (r.FundId != fundId)
            {
                return PartyErrors.MoveFundMismatch;
            }
        }

        return Result.Success();
    }

    /// <summary>The active account with the most of the fund's money, where a cross-fund move happens when nobody names one.</summary>
    public static Task<Guid?> AccountOfAsync(FinanceDbContext db, IFundContext fundContext, Guid fundId, CancellationToken ct) =>
        db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive)
            .OrderByDescending(a => db.MoneyLedger.ApplyFundScope(fundContext).Where(e => e.AccountId == a.Id && e.FundId == fundId).Sum(e => e.Amount))
            .ThenByDescending(a => a.IsMain).ThenBy(a => a.Number)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);
}
