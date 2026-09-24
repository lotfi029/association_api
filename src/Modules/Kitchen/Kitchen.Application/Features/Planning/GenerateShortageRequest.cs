using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GenerateShortageRequestValidator : AbstractValidator<GenerateShortageRequestCommand>
{
    public GenerateShortageRequestValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. D-KIT-21: Approved-only. Reuses
/// <see cref="GetProductionPlanRequirementsHandler"/>'s own computation rather than duplicating it -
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
internal sealed class GenerateShortageRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IQueryHandler<GetProductionPlanRequirementsQuery, IReadOnlyList<ProductionPlanRequirementItem>> requirementsHandler)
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

        Result<IReadOnlyList<ProductionPlanRequirementItem>> requirementsResult = await requirementsHandler.HandleAsync(new GetProductionPlanRequirementsQuery(plan.Id), ct);
        if (requirementsResult.IsFailure)
        {
            return Result.Failure<Guid>(requirementsResult.Error);
        }

        List<ProductionPlanRequirementItem> shortages = [.. requirementsResult.Value!.Where(r => r.ShortfallQty > 0)];
        Dictionary<Guid, decimal> inTransit = await GetInTransitQtyAsync(plan.KitchenId, ct);

        List<(Guid ProductId, decimal Qty)> adjustedShortages =
        [
            .. shortages
                .Select(s => (s.ProductId, Qty: s.ShortfallQty - (inTransit.TryGetValue(s.ProductId, out decimal qty) ? qty : 0)))
                .Where(s => s.Qty > 0),
        ];

        if (adjustedShortages.Count == 0)
        {
            return Result.Failure<Guid>(PlanErrors.NoShortages);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        var request = MaterialRequest.Create(number, plan.KitchenId, plan.PlanDate, plan.Id);
        db.MaterialRequests.Add(request);

        foreach ((Guid productId, decimal qty) in adjustedShortages)
        {
            db.MaterialRequestLines.Add(MaterialRequestLine.Create(request.Id, productId, qty));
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

    /// <summary>KFIX-1/F4: quantities already issued into a Pending (not yet Received)
    /// <c>KitchenDelivery</c> for this kitchen, summed per product - the same
    /// <c>KitchenDeliveryStatus.Pending</c> definition of "in transit" <c>GetKitchenDashboard.cs</c>
    /// already uses. Subtracted from a plan's own shortfall before generating a request, so a
    /// shipment already on its way isn't requested a second time.</summary>
    private async Task<Dictionary<Guid, decimal>> GetInTransitQtyAsync(Guid kitchenId, CancellationToken ct)
    {
        IQueryable<Domain.Deliveries.KitchenDelivery> pendingDeliveries = db.KitchenDeliveries.ApplyKitchenScope(kitchenContext)
            .Where(d => d.KitchenId == kitchenId && d.Status == KitchenDeliveryStatus.Pending);

        return await db.KitchenDeliveryLines
            .Join(pendingDeliveries, l => l.DeliveryId, d => d.Id, (l, d) => l)
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(l => l.IssuedQty) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);
    }
}
