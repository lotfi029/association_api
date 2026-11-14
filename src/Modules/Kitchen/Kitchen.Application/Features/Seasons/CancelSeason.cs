using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

internal sealed class CancelSeasonValidator : AbstractValidator<CancelSeasonCommand>
{
    public CancelSeasonValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب إلغاء الموسم مطلوب.").MaximumLength(500);
    }
}

/// <summary>KV2 (BRD SE-6): cancel a season only when nothing was produced in it (no confirmed run). Its open operational plans
/// and its production lines that never ran are cancelled with it; the kitchen keeps its state (a Planned season never
/// activated it; an Active one is ended without producing anything).</summary>
internal sealed class CancelSeasonHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider time)
    : ICommandHandler<CancelSeasonCommand>
{
    public async Task<Result> HandleAsync(CancelSeasonCommand command, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (season is null)
        {
            return SeasonErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, season.KitchenId, ct);
        if (await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AnyAsync(r => r.SeasonId == season.Id, ct))
        {
            return SeasonErrors.HasProduction;
        }

        Result cancelled = season.Cancel(command.Reason);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        DateOnly today = OrganizationCalendar.Today(time);
        DateTime now = time.GetUtcNow().UtcDateTime;
        List<OperationalPlan> plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext)
            .Where(p => p.SeasonId == season.Id && p.Status != OperationalPlanStatus.Completed && p.Status != OperationalPlanStatus.Closed
                && p.Status != OperationalPlanStatus.Cancelled)
            .ToListAsync(ct);
        foreach (OperationalPlan plan in plans)
        {
            OperationalPlanStatus from = plan.Status;
            Result planCancelled = plan.Cancel(command.Reason, 0, today);
            if (planCancelled.IsFailure)
            {
                return planCancelled;
            }

            db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, from, plan.Status, "season cancelled", null, now));
        }

        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.SeasonId == season.Id && l.Status != ProductionLineStatus.Cancelled && l.Status != ProductionLineStatus.Produced
                && l.Status != ProductionLineStatus.ClosedShort)
            .ToListAsync(ct);
        foreach (ProductionLine line in lines)
        {
            Result lineCancelled = line.Cancel(command.Reason, now);
            if (lineCancelled.IsFailure)
            {
                return lineCancelled;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
