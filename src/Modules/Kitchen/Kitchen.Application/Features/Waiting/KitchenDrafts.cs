using Kitchen.Application.Features.Production;
using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Drafts;

namespace Kitchen.Application.Features.Waiting;

/// <summary>The drafts of kind 39 in the kitchen: production lines and meal distributions.</summary>
internal sealed class KitchenDrafts(KitchenDbContext db) : IDraftSource
{
    public async Task<IReadOnlyList<UnfinishedDraft>> GetAsync(DateTime madeBeforeUtc, CancellationToken ct = default)
    {
        // A line stores no maker: its first status row does.
        IQueryable<ProductionLineStatusHistory> first = ProductionReads.FirstStatusRows(db);
        var lines = (await db.ProductionLines.AsNoTracking()
                .Where(l => l.Status == ProductionLineStatus.Draft)
                .Select(l => new
                {
                    l.Id,
                    Made = first.Where(h => h.LineId == l.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id).Select(h => new { h.EmployeeId, h.AtUtc }).FirstOrDefault(),
                })
                .ToListAsync(ct))
            .Where(l => l.Made is { EmployeeId: not null } && l.Made.AtUtc < madeBeforeUtc);
        var distributions = await db.MealDistributions.AsNoTracking()
            .Where(d => d.Status == MealDistributionStatus.Draft && d.EmployeeId != null && d.CreatedAtUtc < madeBeforeUtc)
            .Select(d => new { d.Id, MadeBy = d.EmployeeId!.Value })
            .ToListAsync(ct);

        return
        [
            .. lines.Select(l => new UnfinishedDraft(l.Id, "بند إنتاج", l.Made!.EmployeeId!.Value, [KitchenPermissions.Production.Create])),
            .. distributions.Select(d => new UnfinishedDraft(d.Id, "صرف وجبات", d.MadeBy, [KitchenPermissions.MealDistributions.Confirm])),
        ];
    }
}
