using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Enums;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class UpdateNeedValidator : AbstractValidator<UpdateNeedCommand>
{
    public UpdateNeedValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.RequiredQuantity).GreaterThan(0);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>split-sup-ben/D-SPL-11 &amp; Phase 1/Phase 4: lock before load, same reasoning as
/// <see cref="PauseNeedHandler"/> - a concurrent <c>ConfirmDistribution</c> (Inventory) must not
/// evaluate this need's entitlement against a stale <see cref="BeneficiaryNeed.RequiredQuantity"/>/
/// <c>EndDate</c> while this update is in flight.</summary>
internal sealed class UpdateNeedHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateNeedCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryNeedLock.KeyFor(command.Id)], ct);

        BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return Result.Failure(NeedErrors.NotFound);
        }

        if (need.Status is NeedStatus.Completed or NeedStatus.Cancelled)
        {
            return Result.Failure(NeedErrors.AlreadyTerminal);
        }

        if (command.EndDate is not null && command.EndDate.Value < need.StartDate)
        {
            return Result.Failure(NeedErrors.InvalidDateRange);
        }

        bool overlaps = await CreateNeedHandler.HasOverlapAsync(
            db, need.BeneficiaryId, need.ProductId, need.StartDate, command.EndDate, excludeId: need.Id, ct);
        if (overlaps)
        {
            return Result.Failure(NeedErrors.Overlap);
        }

        need.Update(command.RequiredQuantity, command.EndDate, command.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
