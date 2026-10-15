using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Kitchen.Contracts;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Discovery;

/// <summary>DA-2: Kitchen's document numbers — production orders (<c>Kitchen.Production.View</c>) and production plans
/// (<c>Kitchen.Plans.View</c>), each only in the caller's kitchens (<c>ApplyKitchenScope</c>); KX: extras
/// (<c>Kitchen.Extras.View</c>, kind <c>production-extra</c>) through <c>ApplyKitchenApprovalScope</c>.</summary>
internal sealed class KitchenSearchSource(KitchenDbContext db, ICurrentUser currentUser, IKitchenContext kitchenContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        string pattern = LikePattern.Contains(text)!;
        var docs = new List<(DateTime At, SearchHit Hit)>();

        if (currentUser.HasPermission(KitchenPermissions.Production.View))
        {
            var orders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
                .Where(o => EF.Functions.ILike(o.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(o => o.CreatedAtUtc).Take(take)
                .Select(o => new { o.Id, o.Number, o.CreatedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(orders.Select(o => (o.CreatedAtUtc, new SearchHit(o.Id, o.Number, "أمر إنتاج", "production-order"))));
        }

        if (currentUser.HasPermission(KitchenPermissions.Plans.View))
        {
            var plans = await db.ProductionPlans.ApplyKitchenScope(kitchenContext)
                .Where(p => EF.Functions.ILike(p.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(p => p.CreatedAtUtc).Take(take)
                .Select(p => new { p.Id, p.Number, p.CreatedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(plans.Select(p => (p.CreatedAtUtc, new SearchHit(p.Id, p.Number, "خطة إنتاج", "production-plan"))));
        }

        // KX: extras (KXR_) with Kitchen.Extras.View - an approver finds any kitchen's (C1), others their own.
        if (currentUser.HasPermission(KitchenPermissions.Extras.View))
        {
            var extras = await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser)
                .Where(e => EF.Functions.ILike(e.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(e => e.RequestedAtUtc).Take(take)
                .Select(e => new { e.Id, e.Number, e.RequestedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(extras.Select(e => (e.RequestedAtUtc, new SearchHit(e.Id, e.Number, "مادة إضافية", "production-extra"))));
        }

        return docs.Count == 0
            ? []
            : [new SearchGroup("documents", "المستندات", docs.OrderByDescending(d => d.At).Take(take).Select(d => d.Hit).ToList())];
    }
}

/// <summary>DA-3: Kitchen's activity — production order status changes (<c>ProductionOrderStatusHistory</c>, insert-only),
/// only with <c>Kitchen.Production.View</c> and only for orders of the caller's kitchens. The status words are
/// <see cref="KitchenCsvLabels"/>' (the twins of association_web's <c>STATUS_MAP</c>).</summary>
internal sealed class KitchenActivitySource(KitchenDbContext db, ICurrentUser currentUser, IKitchenContext kitchenContext) : IRecentActivitySource
{
    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(KitchenPermissions.Production.View))
        {
            return [];
        }

        var rows = await db.ProductionOrderStatusHistory
            .Join(db.ProductionOrders.ApplyKitchenScope(kitchenContext), h => h.OrderId, o => o.Id, (h, o) => new { h.AtUtc, h.EmployeeId, h.ToStatus, o.Id, o.Number })
            .OrderByDescending(x => x.AtUtc).Take(take)
            .ToListAsync(ct);

        return rows.Select(r => new ActivityEntry(
                r.AtUtc, r.EmployeeId, $"أمر الإنتاج {r.Number}: {KitchenCsvLabels.Status(r.ToStatus.ToString()) ?? r.ToStatus.ToString()}",
                $"/kitchen/production?tab=orders&open={r.Id}"))
            .ToList();
    }
}
