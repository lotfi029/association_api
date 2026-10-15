using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>KX: the nav badge. Pending approval through <c>ApplyKitchenApprovalScope</c> (an approver sees every kitchen,
/// C1) and only for an approver - nobody else can act on it; needs action (C5: approved, purchase cancelled) through
/// <c>ApplyKitchenScope</c> - the kitchen's own staff act on it. Two counts, two queries.</summary>
internal sealed class GetExtrasBadgeHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetExtrasBadgeQuery, ExtrasBadge>
{
    public async Task<Result<ExtrasBadge>> HandleAsync(GetExtrasBadgeQuery query, CancellationToken ct = default)
    {
        // KXF-3 (L6): the approver's own requests are left out - SoD forbids approving them, so they are not "to act on".
        Guid? me = Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;
        int pending = KitchenApprovalScope.IsApprover(currentUser)
            ? await db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser)
                .CountAsync(e => e.Status == ExtraStatus.PendingApproval && e.RequestedByEmployeeId != me, ct)
            : 0;
        // KXF-5 (W1): one definition - approved, purchase cancelled, not resolved by a reduce; kitchen-scoped.
        int needsAction = await ExtraNeedsAction.Apply(db.ProductionExtras.AsNoTracking(), kitchenContext).CountAsync(ct);
        return Result.Success(new ExtrasBadge(pending, needsAction));
    }
}
