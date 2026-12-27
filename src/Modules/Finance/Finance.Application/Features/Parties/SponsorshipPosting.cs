using System.Data.Common;
using Beneficiaries.Contracts;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Events;
using Finance.Contracts.Parties;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.IntegrationEvents;
using Finance.Infrastructure.Parties;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Parties;

/// <summary>
/// PTY decision 14: <see cref="ISponsorshipPosting"/>. A Finance context on the caller's connection and transaction runs the
/// same steps as «ترحيل» (<c>SubmitTransactionHandler</c>): the system draft (<see cref="SponsorshipMoney"/>, the outbox
/// handler's writer), the account, the income/expense rules, the balance check, <c>Submit</c> and
/// <see cref="TransactionApproval"/> (party ledger included). Nothing new decides money here.
/// <para>
/// The status trail: the command decorator dispatches domain events only for its own (Beneficiaries) context, so the
/// <see cref="TransactionStatusChanged"/> events raised here are written to <c>fin.TransactionStatusHistory</c> by this
/// class - exactly what <c>TransactionStatusHistoryHandler</c> writes. Any other domain event fails closed.
/// </para>
/// </summary>
internal sealed class SponsorshipPosting(
    IServiceProvider services, IFundContext fundContext, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory families, FinanceDbContext scoped) : ISponsorshipPosting
{
    public Task<Result<Guid>> PostPaymentAsync(
        DbContext caller, SponsorPaymentConfirmed payment, Guid accountId, Guid employeeId, CancellationToken ct) =>
        PostAsync(caller, db => SponsorshipMoney.ForPaymentAsync(db, payment, ct), accountId, employeeId, null, ct);

    public Task<Result<Guid>> PostOrderAsync(
        DbContext caller, SponsorOrderExecuted order, Guid accountId, Guid employeeId, FundConsent? consent, CancellationToken ct) =>
        PostAsync(caller, db => SponsorshipMoney.ForOrderAsync(db, order, ct), accountId, employeeId, consent, ct);

    public Task<PocketCloseCheck> GetCloseCheckAsync(Guid fundId, CancellationToken ct) => PocketClosing.CheckAsync(scoped, fundContext, fundId, ct);

    public async Task<Result> ClosePocketAsync(DbContext caller, PocketClose close, Guid employeeId, CancellationToken ct)
    {
        await using FinanceDbContext db = Open(caller);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        Result closed = await PocketClosing.CloseAsync(db, fundContext, close, employeeId, nowUtc, ct);
        if (closed.IsFailure)
        {
            return closed;
        }

        WriteStatusHistory(db, nowUtc);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<SponsorshipPostAccount>> GetAccountsAsync(CancellationToken ct)
    {
        var accounts = await scoped.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive)
            .OrderByDescending(a => a.IsMain).ThenBy(a => a.Number)
            .Select(a => new { a.Id, a.Number, a.NameAr, a.Balance })
            .ToListAsync(ct);
        List<SponsorshipPostAccount> rows = [];
        foreach (var a in accounts)
        {
            decimal held = await TransactionRules.PendingOutflowAsync(scoped, a.Id, Guid.Empty, ct);
            rows.Add(new SponsorshipPostAccount(a.Id, a.Number, a.NameAr, a.Balance, a.Balance - held));
        }

        return rows;
    }

    private async Task<Result<Guid>> PostAsync(
        DbContext caller, Func<FinanceDbContext, Task<FinancialTransaction?>> draft, Guid accountId, Guid employeeId, FundConsent? consent,
        CancellationToken ct)
    {
        await using FinanceDbContext db = Open(caller);
        FinancialTransaction? doc = await draft(db);
        if (doc is null)
        {
            return Result.Failure<Guid>(TransactionErrors.AmountRequired);
        }

        // The row lock first (R2), then a fresh read of what a concurrent action may have changed.
        await TransactionLock.LockAsync(db, doc.Id, ct);
        await db.Entry(doc).ReloadAsync(ct);

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, doc.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(TransactionErrors.NotFound);
        }

        if (doc.Status == TransactionStatus.Approved && doc.AccountId == accountId)
        {
            return Result.Success(doc.Id); // already posted (a replay)
        }

        if (doc.Status != TransactionStatus.Draft)
        {
            return Result.Failure<Guid>(TransactionErrors.InvalidTransition);
        }

        if (doc.NeedsReview)
        {
            return Result.Failure<Guid>(TransactionErrors.SponsorshipNeedsReview);
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, accountId, ct);
        if (account.IsFailure)
        {
            return Result.Failure<Guid>(account.Error!);
        }

        Result assigned = doc.AssignAccount(accountId);
        if (assigned.IsFailure)
        {
            return Result.Failure<Guid>(assigned.Error!);
        }

        // The posting reads the draft's party lines from the database: they and the account are saved first.
        await db.SaveChangesAsync(ct);

        // PTY rule 10: a party that may not take new money (inactive sponsor or family, closed account) leaves the document a
        // Draft with the picked account - the confirm or execute still succeeds (the cash really arrived / the order stands)
        // and its finance state stays Waiting. Approving here would fail and roll back the caller's whole command; the
        // refusal surfaces when someone submits the Draft (409 Party.Inactive / Party.AccountClosed).
        Result partyState = await PartyLedgerWriter.CheckPlannedLinesAsync(db, doc.Id, suppliers, families, ct);
        if (partyState.IsFailure)
        {
            return Result.Success(doc.Id);
        }

        Result<DocumentPlace> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, timeProvider, new TransactionRefs(suppliers, families), doc.Type,
            doc.Date, doc.AccountId, doc.FundId, doc.CategoryId, doc.PaymentMethod, doc.SourceSupplierId, doc.PayeeSupplierId, doc.PayeeFamilyId,
            allowReservedCategory: true, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<Guid>(checkd.Error!);
        }

        if (doc.Type == TransactionType.Expense)
        {
            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
                .Where(a => a.Id == accountId).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, accountId, doc.Id, ct);
            if (doc.Amount > balance - reserved)
            {
                return Result.Failure<Guid>(FinanceErrors.InsufficientBalance);
            }
        }

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        Result submitted = doc.Submit(employeeId, nowUtc);
        if (submitted.IsFailure)
        {
            return Result.Failure<Guid>(submitted.Error!);
        }

        Result<FinancialTransaction> posted = await TransactionApproval.ApproveAsync(
            db, fundContext, doc.Id, employeeId, nowUtc, ct, ownedDocument: doc, suppliers: suppliers, families: families,
            consent: new FundConsentBudget(consent));
        if (posted.IsFailure)
        {
            return Result.Failure<Guid>(posted.Error!);
        }

        WriteStatusHistory(db, nowUtc);
        await db.SaveChangesAsync(ct);
        return Result.Success(doc.Id);
    }

    private static void WriteStatusHistory(FinanceDbContext db, DateTime nowUtc)
    {
        foreach (SharedKernel.Entity entity in db.ChangeTracker.Entries<SharedKernel.Entity>().Select(e => e.Entity).ToList())
        {
            foreach (IDomainEvent e in entity.DomainEvents)
            {
                if (e is not TransactionStatusChanged changed)
                {
                    throw new InvalidOperationException($"SponsorshipPosting can't dispatch {e.GetType().Name}.");
                }

                db.TransactionStatusHistory.Add(TransactionStatusHistory.Record(
                    changed.TransactionId, changed.FromStatus, changed.ToStatus, changed.EmployeeId, nowUtc, changed.Reason));
            }

            entity.ClearDomainEvents();
        }
    }

    private FinanceDbContext Open(DbContext caller)
    {
        IDbContextTransaction tx = caller.Database.CurrentTransaction
            ?? throw new InvalidOperationException("ISponsorshipPosting needs the caller's open transaction.");
        DbConnection connection = caller.Database.GetDbConnection();
        FinanceDbContext db = new(services.GetRequiredService<DbContextOptions<FinanceDbContext>>());
        db.Database.SetDbConnection(connection, contextOwnsConnection: false);
        db.Database.UseTransaction(tx.GetDbTransaction());
        return db;
    }
}
