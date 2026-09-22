using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class PauseNeedValidator : AbstractValidator<PauseNeedCommand>
{
    public PauseNeedValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Needs.ChangeStatus.</summary>
internal sealed class PauseNeedHandler(InventoryDbContext db) : ICommandHandler<PauseNeedCommand>
{
    public async Task<Result> HandleAsync(PauseNeedCommand command, CancellationToken ct = default)
    {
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

/// <summary>Inventory.Needs.ChangeStatus.</summary>
internal sealed class ResumeNeedHandler(InventoryDbContext db) : ICommandHandler<ResumeNeedCommand>
{
    public async Task<Result> HandleAsync(ResumeNeedCommand command, CancellationToken ct = default)
    {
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
/// not only automatically for a fully-distributed One Time one.</summary>
internal sealed class CompleteNeedHandler(InventoryDbContext db) : ICommandHandler<CompleteNeedCommand>
{
    public async Task<Result> HandleAsync(CompleteNeedCommand command, CancellationToken ct = default)
    {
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
/// Complete), matching the split <c>InventoryPermissions.Needs</c> already declares.</summary>
internal sealed class CancelNeedHandler(InventoryDbContext db) : ICommandHandler<CancelNeedCommand>
{
    public async Task<Result> HandleAsync(CancelNeedCommand command, CancellationToken ct = default)
    {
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
