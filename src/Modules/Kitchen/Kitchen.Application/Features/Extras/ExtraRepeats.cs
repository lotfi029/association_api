using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Extras;

/// <summary>KX (X-D11): the one repeat rule - per (meal, material), the APPROVED extras requested in the 30 days before
/// <c>endUtc</c>; 3 or more → «اقتراح تحديث الوصفة». The caller passes an already-scoped query.</summary>
internal static class ExtraRepeats
{
    public const int Threshold = 3;
    public const int WindowDays = 30;

    public static async Task<Dictionary<(Guid MealId, Guid ProductId), int>> CountsAsync(
        IQueryable<ProductionExtra> scoped, DateTime endUtc, CancellationToken ct)
    {
        DateTime start = endUtc.AddDays(-WindowDays);
        var rows = await scoped
            .Where(e => e.Status == ExtraStatus.Approved && e.RequestedAtUtc >= start && e.RequestedAtUtc < endUtc)
            .GroupBy(e => new { e.MealId, e.ProductId })
            .Select(g => new { g.Key.MealId, g.Key.ProductId, Count = g.Count() })
            .ToListAsync(ct);
        return rows.ToDictionary(r => (r.MealId, r.ProductId), r => r.Count);
    }
}
