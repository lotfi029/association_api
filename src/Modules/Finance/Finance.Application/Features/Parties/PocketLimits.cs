using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Parties;

internal sealed class SetPocketLimitValidator : AbstractValidator<SetPocketLimitCommand>
{
    public SetPocketLimitValidator()
    {
        RuleFor(x => x.PartyAccountId).NotEmpty().WithMessage("اختر حساب الكفيل.");
        RuleFor(x => x.FundId).NotEmpty().WithMessage("اختر الصندوق.");
        RuleFor(x => x.SponsorshipId).NotEmpty().WithMessage("اختر الكفالة.");
        RuleFor(x => x.SpendLimit!.Value)
            .GreaterThan(0).WithMessage("الحد يجب أن يكون أكبر من صفر.")
            .LessThanOrEqualTo(PartyPocketLimit.MaxLimit).WithMessage("الحد أكبر من المسموح.")
            .PrecisionScale(18, 2, true).WithMessage("الحد بخانتين عشريتين على الأكثر.")
            .When(x => x.SpendLimit is not null);
    }
}

/// <summary>PTY decision 13 (<c>Finance.PartyAccounts.Move</c>). Takes the pocket key first (the same key an execute takes
/// before it reads the pocket), so a cap never changes under an order being planned. A null limit removes the row - a
/// recorded BR-007 configuration exception (the shape of a sponsor's grace reset); the audit log keeps the old value.</summary>
internal sealed class SetPocketLimitHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetPocketLimitCommand>
{
    public async Task<Result> HandleAsync(SetPocketLimitCommand command, CancellationToken ct)
    {
        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, command.FundId, ct);
        if (inScope.IsFailure)
        {
            return inScope;
        }

        await AdvisoryLock.AcquireXactAsync(db, [PartyLocks.PocketKey(command.PartyAccountId, command.FundId)], ct);
        PartyAccount? account = await db.PartyAccounts.FirstOrDefaultAsync(a => a.Id == command.PartyAccountId, ct);
        if (account is null)
        {
            return PartyErrors.NotFound;
        }

        if (account.PartyType != PartyType.Sponsor)
        {
            return PartyErrors.NotSponsor;
        }

        PartyPocketLimit? limit = await db.PartyPocketLimits.FirstOrDefaultAsync(
            l => l.PartyAccountId == account.Id && l.FundId == command.FundId && l.SponsorshipId == command.SponsorshipId, ct);
        if (command.SpendLimit is not { } value)
        {
            if (limit is not null)
            {
                db.PartyPocketLimits.Remove(limit);
            }
        }
        else if (limit is null)
        {
            Result<PartyPocketLimit> created = PartyPocketLimit.Create(account.Id, command.FundId, command.SponsorshipId, value);
            if (created.IsFailure)
            {
                return created.Error;
            }

            db.PartyPocketLimits.Add(created.Value!);
        }
        else
        {
            Result set = limit.SetLimit(value);
            if (set.IsFailure)
            {
                return set;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
