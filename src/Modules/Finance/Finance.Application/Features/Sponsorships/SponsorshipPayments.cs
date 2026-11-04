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
/// active and of the sponsorship's fund (409 <c>Sponsorship.AccountFundMismatch</c>). The date can't be after today (400
/// <c>Finance.FutureDate</c> - BS-A5/R5: it is the allocation's as-of date). BS-A5: never refused for its size; the approval
/// allocates it FIFO over the periods started by its date (<see cref="SponsorshipLedger"/>) and the rest stays income.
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

        if (s.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship is paid through the sponsor (POST /api/finance/sponsors/{id}/payments).
            return Result.Failure<Guid>(SponsorshipErrors.ModelMonthly);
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

        var recorder = Guid.Parse(currentUser.UserId!);
        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        Result<FinancialTransaction> paymentResult = FinancialTransaction.NewIncome(
            number, command.Date, command.Amount, a.Id, s.FundId, a.FundKind, s.CategoryId, method, s.SponsorSupplierId, null,
            command.Reference, command.Notes, null, null, s.Id, recorder);
        if (paymentResult.IsFailure)
        {
            return paymentResult.Error;
        }

        FinancialTransaction payment = paymentResult.Value!;
        Result submitResult = payment.Submit(recorder, timeProvider.GetUtcNow().UtcDateTime);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        db.FinancialTransactions.Add(payment);
        await db.SaveChangesAsync(ct);
        return Result.Success(payment.Id);
    }
}

/// <summary>Shared reads over a sponsorship's payments.</summary>
internal static class SponsorshipQueries
{
    public static Task<bool> HasPendingPaymentAsync(FinanceDbContext db, IFundContext fundContext, Guid sponsorshipId, CancellationToken ct) =>
        db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .AnyAsync(t => t.SponsorshipId == sponsorshipId && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval, ct);
}
