using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Sponsorships;

internal sealed class RecordSponsorshipPaymentValidator : AbstractValidator<RecordSponsorshipPaymentCommand>
{
    public RecordSponsorshipPaymentValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.AccountId).NotEmpty();
    }
}

/// <summary>
/// Finance.Sponsorships.RecordPayment (plan §2 "Sponsorship payment", D-FIN-16). Creates an Income - the sponsorship's fund
/// and category («كفالات» by default), the sponsor as source, <c>SponsorshipId</c> set - straight into PendingApproval
/// (the recorder is its creator and submitter). The sponsorship must be Active or Suspended; the account must be in scope,
/// active and of the sponsorship's fund (409 <c>Sponsorship.AccountFundMismatch</c>). Under the Reject policy the amount
/// must fit the remaining total minus live credit and other pending payments (409 <c>Sponsorship.Overpaid</c>) - an early
/// warning; the approval re-checks it under the installment locks and allocates FIFO (<see cref="SponsorshipLedger"/>).
/// </summary>
internal sealed class RecordSponsorshipPaymentHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RecordSponsorshipPaymentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RecordSponsorshipPaymentCommand command, CancellationToken ct = default)
    {
        Sponsorship? s = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (s is null)
        {
            return Result.Failure<Guid>(SponsorshipErrors.NotFound);
        }

        if (s.Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            return Result.Failure<Guid>(SponsorshipErrors.InvalidTransition);
        }

        if (command.Date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<Guid>(FinanceErrors.FutureDate);
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, command.AccountId, ct);
        if (account.IsFailure)
        {
            return Result.Failure<Guid>(account.Error);
        }

        ResolvedAccount a = account.Value!;
        if (a.FundId != s.FundId)
        {
            return Result.Failure<Guid>(SponsorshipErrors.AccountFundMismatch);
        }

        if (!a.IsActive)
        {
            return Result.Failure<Guid>(FinanceErrors.AccountInactive);
        }

        if (!a.FundIsActive)
        {
            return Result.Failure<Guid>(FinanceErrors.FundInactive);
        }

        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result methodCheck = TransactionRules.CheckPaymentMethod(method, a.Type);
        if (methodCheck.IsFailure)
        {
            return Result.Failure<Guid>(methodCheck.Error);
        }

        (_, OverpaymentPolicy policy) = await SponsorshipLedger.SettingsForAsync(db, s.SponsorSupplierId, ct);
        if (policy == OverpaymentPolicy.Reject)
        {
            decimal remaining = await db.SponsorshipInstallments.AsNoTracking()
                .Where(i => i.SponsorshipId == s.Id && i.State == InstallmentState.Open)
                .SumAsync(i => i.ExpectedAmount - i.PaidAmount, ct);
            decimal credit = await db.SponsorshipAllocations.AsNoTracking()
                .Where(x => x.SponsorshipId == s.Id && !x.IsReversed && x.InstallmentId == null).SumAsync(x => x.Amount, ct);
            decimal pending = await SponsorshipQueries.PendingPaymentsAsync(db, fundContext, s.Id, ct);
            if (command.Amount > remaining - credit - pending)
            {
                return Result.Failure<Guid>(SponsorshipErrors.Overpaid);
            }
        }

        var recorder = Guid.Parse(currentUser.UserId!);
        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        var payment = FinancialTransaction.NewIncome(
            number, command.Date, command.Amount, a.Id, s.FundId, a.FundKind, s.CategoryId, method, s.SponsorSupplierId, null,
            command.Reference, command.Notes, null, null, s.Id, recorder);
        payment.Submit(recorder, timeProvider.GetUtcNow().UtcDateTime);
        db.FinancialTransactions.Add(payment);
        await db.SaveChangesAsync(ct);
        return Result.Success(payment.Id);
    }
}

/// <summary>Shared reads over a sponsorship's payments.</summary>
internal static class SponsorshipQueries
{
    public static Task<decimal> PendingPaymentsAsync(FinanceDbContext db, IFundContext fundContext, Guid sponsorshipId, CancellationToken ct) =>
        db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.SponsorshipId == sponsorshipId && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval)
            .SumAsync(t => t.Amount, ct);

    public static Task<bool> HasPendingPaymentAsync(FinanceDbContext db, IFundContext fundContext, Guid sponsorshipId, CancellationToken ct) =>
        db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .AnyAsync(t => t.SponsorshipId == sponsorshipId && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval, ct);
}
