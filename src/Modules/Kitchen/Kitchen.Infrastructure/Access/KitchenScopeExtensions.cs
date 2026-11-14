using Kitchen.Contracts;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Domain.Seasons;

namespace Kitchen.Infrastructure.Access;

/// <summary>
/// Mirrors <c>Inventory.Infrastructure.Access.WarehouseScopeExtensions</c>'s own shape exactly -
/// one overload per kitchen-scoped entity (D-KIT-3), no generic method, since each entity reaches
/// its <c>KitchenId</c> column the same direct way. No self fallback, matching
/// <c>ApplyWarehouseScope</c>'s own deliberate difference from Hr's <c>ApplyScope</c>: a caller
/// staffing no kitchen and holding no all-scope permission sees nothing, full stop.
/// </summary>
internal static class KitchenScopeExtensions
{
    /// <summary>KV2: every new kitchen header (<see cref="IKitchenScoped"/>) is narrowed by one generic overload - org-wide
    /// for <c>Kitchens.ViewAll</c>, else the caller's staffed kitchens. Out of scope = not found (404).</summary>
    public static IQueryable<T> ApplyKitchenScope<T>(this IQueryable<T> query, IKitchenContext kitchenContext)
        where T : class, IKitchenScoped =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(x => kitchenContext.StaffedKitchenIds.Contains(x.KitchenId));

#pragma warning disable AMS0002 // this method is the kitchen scope gate itself for MealTransaction - see doc comment above
    public static IQueryable<MealTransaction> ApplyKitchenScope(
        this IQueryable<MealTransaction> query, KitchenDbContext db, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(t => db.MealBatches.Any(b => b.Id == t.MealBatchId && kitchenContext.StaffedKitchenIds.Contains(b.KitchenId)));
#pragma warning restore AMS0002

    public static IQueryable<ProductionExtra> ApplyKitchenScope(this IQueryable<ProductionExtra> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(e => kitchenContext.StaffedKitchenIds.Contains(e.KitchenId));

    public static IQueryable<Season> ApplyKitchenScope(this IQueryable<Season> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(s => kitchenContext.StaffedKitchenIds.Contains(s.KitchenId));

    /// <summary>KV2-K9: a deletion-log row of a kitchen in scope. An org-wide master delete (no kitchen, <c>Guid.Empty</c>) can carry
    /// rows of several kitchens, so it is visible only to an org-wide reader (KZ review).</summary>
    public static IQueryable<Domain.Deletion.DeletionLog> ApplyKitchenScope(this IQueryable<Domain.Deletion.DeletionLog> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(r => r.KitchenId != Guid.Empty && kitchenContext.StaffedKitchenIds.Contains(r.KitchenId));
}
