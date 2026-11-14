using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Kitchen.Contracts;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Discovery;

/// <summary>DA-2 (KV2): Kitchen's document numbers - production requests (<c>KPQ_</c>) and lines (<c>KPO_</c>) with
/// <c>Kitchen.Production.View</c>, operational plans (<c>KOP_</c>) with <c>Kitchen.Plans.View</c>, each only in the caller's
/// kitchens (<c>ApplyKitchenScope</c>); extras (<c>KXR_</c>) through <c>ApplyKitchenApprovalScope</c>.</summary>
internal sealed class KitchenSearchSource(KitchenDbContext db, ICurrentUser currentUser, IKitchenContext kitchenContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        string pattern = LikePattern.Contains(text)!;
        var docs = new List<(DateTime At, SearchHit Hit)>();

        if (currentUser.HasPermission(KitchenPermissions.Production.View))
        {
            var requests = await db.ProductionRequests.ApplyKitchenScope(kitchenContext)
                .Where(r => EF.Functions.ILike(r.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(r => r.CreatedAtUtc).Take(take)
                .Select(r => new { r.Id, r.Number, r.CreatedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(requests.Select(r => (r.CreatedAtUtc, new SearchHit(r.Id, r.Number, "طلب إنتاج", "production-request"))));

            var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
                .Where(l => EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(l => l.CreatedAtUtc).Take(take)
                .Select(l => new { l.Id, l.Number, l.CreatedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(lines.Select(l => (l.CreatedAtUtc, new SearchHit(l.Id, l.Number, "بند إنتاج", "production-line"))));
        }

        if (currentUser.HasPermission(KitchenPermissions.Plans.View))
        {
            var plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext)
                .Where(p => EF.Functions.ILike(p.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(p => p.CreatedAtUtc).Take(take)
                .Select(p => new { p.Id, p.Number, p.CreatedAtUtc })
                .ToListAsync(ct);
            docs.AddRange(plans.Select(p => (p.CreatedAtUtc, new SearchHit(p.Id, p.Number, "خطة تشغيلية", "operational-plan"))));
        }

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

/// <summary>DA-3 (KV2): Kitchen's activity - production line status changes (insert-only history), only with
/// <c>Kitchen.Production.View</c> and only for lines of the caller's kitchens; Arabic words from <see cref="KitchenLabels"/>.</summary>
internal sealed class KitchenActivitySource(KitchenDbContext db, ICurrentUser currentUser, IKitchenContext kitchenContext) : IRecentActivitySource
{
    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(KitchenPermissions.Production.View))
        {
            return [];
        }

        var rows = await db.ProductionLineStatusHistory
            .Join(db.ProductionLines.ApplyKitchenScope(kitchenContext), h => h.LineId, l => l.Id, (h, l) => new { h.AtUtc, h.EmployeeId, h.ToStatus, l.Id, l.Number })
            .OrderByDescending(x => x.AtUtc).Take(take)
            .ToListAsync(ct);

        return rows.Select(r => new ActivityEntry(
                r.AtUtc, r.EmployeeId, $"بند الإنتاج {r.Number}: {KitchenLabels.Line(r.ToStatus.ToString())}",
                $"/kitchen/production?tab=lines&open={r.Id}"))
            .ToList();
    }
}
