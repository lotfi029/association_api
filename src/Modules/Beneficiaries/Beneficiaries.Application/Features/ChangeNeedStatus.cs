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

internal sealed class PauseNeedValidator : AbstractValidator<PauseNeedCommand>
{
    public PauseNeedValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Needs.ChangeStatus. split-sup-ben/D-SPL-11 &amp; Phase 1/Phase 4: takes the
/// same advisory lock Inventory's own <c>ConfirmDistribution</c> takes, before the tracked load -
/// the two must serialise against each other regardless of which module either one runs
/// in.</summary>
internal sealed class PauseNeedHandler(BeneficiariesDbContext db) : ICommandHandler<PauseNeedCommand>
{
    public async Task<Result> HandleAsync(PauseNeedCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryNeedLock.KeyFor(command.Id)], ct);

        BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return Result.Failure(NeedErrors.NotFound);
        }

        if (need.Status != NeedStatus.Active)
        {
            return Result.Failure(NeedErrors.NotActive);
        }

        need.Pause();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ResumeNeedValidator : AbstractValidator<ResumeNeedCommand>
{
    public ResumeNeedValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Needs.ChangeStatus. split-sup-ben/D-SPL-11 &amp; Phase 1/Phase 4: lock
/// before load, same reasoning as <see cref="PauseNeedHandler"/>.</summary>
internal sealed class ResumeNeedHandler(BeneficiariesDbContext db) : ICommandHandler<ResumeNeedCommand>
{
    public async Task<Result> HandleAsync(ResumeNeedCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [BeneficiaryNeedLock.KeyFor(command.Id)], ct);

        BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return Result.Failure(NeedErrors.NotFound);
        }

        if (need.Status != NeedStatus.Paused)
        {
            return Result.Failure(NeedErrors.NotPaused);
        }

        bool overlaps = await CreateNeedHandler.HasOverlapAsync(
            db, need.BeneficiaryId, need.ProductId, need.StartDate, need.EndDate, excludeId: need.Id, ct);
        if (overlaps)
        {
            return Result.Failure(NeedErrors.Overlap);
        }

        need.Resume();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CompleteNeedValidator : AbstractValidator<CompleteNeedCommand>
{
    public CompleteNeedValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Needs.ChangeStatus. FR-NED-003: Completed is reachable by hand for any need,
/// not only automatically for a fully-distributed One Time one. split-sup-ben/D-SPL-11 &amp;
/// Phase 1/Phase 4: lock before load, same reasoning as <see cref="PauseNeedHandler"/>.</summary>
internal sealed class CompleteNeedHandler(BeneficiariesDbContext db) : ICommandHandler<CompleteNeedCommand>
{
    public async Task<Result> HandleAsync(CompleteNeedCommand command, CancellationToken ct = default)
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

        need.Complete();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelNeedValidator : AbstractValidator<CancelNeedCommand>
{
    public CancelNeedValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.Needs.Cancel - its own permission, distinct from ChangeStatus (Pause/Resume/
/// Complete), matching the split <c>InventoryPermissions.Needs</c> already declares.
/// split-sup-ben/D-SPL-11 &amp; Phase 1/Phase 4: lock before load, same reasoning as
/// <see cref="PauseNeedHandler"/>.</summary>
internal sealed class CancelNeedHandler(BeneficiariesDbContext db) : ICommandHandler<CancelNeedCommand>
{
    public async Task<Result> HandleAsync(CancelNeedCommand command, CancellationToken ct = default)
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

        need.Cancel(command.Reason);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
