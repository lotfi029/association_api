using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;

namespace Kitchen.Infrastructure.Lines;

/// <summary>
/// The lines that wait for someone (association_docs#300): the one rule of the kitchen's page and of the notifications 21, 22 and
/// 23. What a closed line still keeps (24) is <see cref="LineLeftovers"/>. The days are the kitchen's settings
/// (<see cref="Kitchen.Domain.Settings.ProductionSetting"/>).
/// </summary>
internal static class LinesWaiting
{
    /// <summary>Waiting for materials, planned within <paramref name="days"/> days or before today, with no live material request
    /// (nothing asked for yet).</summary>
    public static IQueryable<ProductionLine> ShortOfMaterials(KitchenDbContext db, DateOnly today, int days)
    {
        DateOnly until = today.AddDays(days);
        return db.ProductionLines.Where(l => l.Status == ProductionLineStatus.AwaitingMaterials && l.PlannedDate <= until
            && !db.MaterialRequests.Any(r => r.LineId == l.Id
                && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled)));
    }

    /// <summary>Its materials are in: «بدء الإنتاج» is the next step. «جاهزة» in the list of the lines.</summary>
    public static IQueryable<ProductionLine> ReadyToStart(KitchenDbContext db) => db.ProductionLines.Where(l => l.Status == ProductionLineStatus.Ready);

    /// <summary>In production, and started at <paramref name="by"/> or before.</summary>
    public static IQueryable<ProductionLine> InProductionSince(KitchenDbContext db, DateTime by) =>
        db.ProductionLines.Where(l => l.Status == ProductionLineStatus.InProduction && l.FirstRunAtUtc != null && l.FirstRunAtUtc <= by);

    /// <summary>A line in production that started at this moment or before should have been finished.</summary>
    public static DateTime ToFinishSince(DateTime now, int days) => now.AddDays(-days);
}
