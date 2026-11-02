using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GenerateShortageRequestValidator : AbstractValidator<GenerateShortageRequestCommand>
{
    public GenerateShortageRequestValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. D-KIT-21: Approved-only. Reuses
/// <see cref="PlanShortageCalculator"/> (KW-A) rather than duplicating it -
/// creates one Draft <c>MaterialRequest</c> (<c>SourcePlanId</c> set) with one line per ingredient
/// product whose shortfall (minus what's already in transit, KFIX-1/F4) is positive.
/// <para>
/// <b>KFIX-1/F4 - idempotency:</b> a plan may have at most one LIVE (Draft/Submitted/
/// PartiallyIssued) generated request at a time - checked in application code first (the common
/// case, a clean 409 with no wasted work), backed by
/// <c>MaterialRequestConfiguration.cs</c>'s own partial unique index
/// <c>IX_MaterialRequests_SourcePlanId_Live</c> (the concurrent-click race). A unique-violation on
/// that index aborts the whole Postgres transaction; this handler returns the same
/// <see cref="PlanErrors.ShortageRequestExists"/> failure without touching the database again, and
/// <c>DomainEventDispatchDecorator</c> rolls the ambient transaction back on that
/// <see cref="Result.Failure(Error)"/> - no partial write survives either path.
/// </para>
/// </summary>
internal sealed class GenerateShortageRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<GenerateShortageRequestCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(GenerateShortageRequestCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<Guid>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, plan.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure<Guid>(PlanErrors.NotApproved);
        }

        bool hasLiveRequest = await db.MaterialRequests.AnyAsync(r =>
            r.SourcePlanId == plan.Id
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);
        if (hasLiveRequest)
        {
            return Result.Failure<Guid>(PlanErrors.ShortageRequestExists);
        }

        // Requirement - free kitchen stock - in transit, from the shared PlanShortageCalculator. Not unchanged since KW-A:
        // SE-A2 netted the Ready reservation out of stock, and FIX-1 (A4) measures expiry against today through the one
        // KitchenFreeStock rule (review §5 claim 7).
        IReadOnlyList<(Guid ProductId, decimal Qty)> adjustedShortages =
            await PlanShortageCalculator.ShortfallAsync(db, kitchenContext, plan, null, OrganizationCalendar.Today(timeProvider), ct);

        if (adjustedShortages.Count == 0)
        {
            return Result.Failure<Guid>(PlanErrors.NoShortages);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        Result<MaterialRequest> requestResult = MaterialRequest.Create(number, plan.KitchenId, plan.PlanDate, plan.Id, MaterialRequestPurpose.Initial).AddTo(db.MaterialRequests);
        if (requestResult.IsFailure)
        {
            return requestResult.Error;
        }

        MaterialRequest request = requestResult.Value!;

        foreach ((Guid productId, decimal qty) in adjustedShortages)
        {
            Result<MaterialRequestLine> materialRequestLine1 = MaterialRequestLine.Create(request.Id, productId, qty).AddTo(db.MaterialRequestLines);
            if (materialRequestLine1.IsFailure)
            {
                return materialRequestLine1.Error;
            }

        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "IX_MaterialRequests_SourcePlanId_Live")
        {
            // Postgres aborts the whole transaction on the unique-violation; this handler returns
            // the failure Result without calling SaveChangesAsync again, and
            // DomainEventDispatchDecorator rolls the ambient transaction back on that
            // Result.Failure - no partial write survives (the concurrent-click race backstop for
            // the application-level check above).
            return Result.Failure<Guid>(PlanErrors.ShortageRequestExists);
        }

        return Result.Success(request.Id);
    }
}
