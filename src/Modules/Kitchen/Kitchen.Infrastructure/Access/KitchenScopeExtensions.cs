using Kitchen.Contracts;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Seasons;
using Kitchen.Domain.Stock;
using Kitchen.Domain.WriteOffs;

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
    public static IQueryable<KitchenStock> ApplyKitchenScope(this IQueryable<KitchenStock> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(s => kitchenContext.StaffedKitchenIds.Contains(s.KitchenId));

    public static IQueryable<KitchenStockTransaction> ApplyKitchenScope(this IQueryable<KitchenStockTransaction> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(t => kitchenContext.StaffedKitchenIds.Contains(t.KitchenId));

    public static IQueryable<MaterialRequest> ApplyKitchenScope(this IQueryable<MaterialRequest> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(r => kitchenContext.StaffedKitchenIds.Contains(r.KitchenId));

    public static IQueryable<KitchenDelivery> ApplyKitchenScope(this IQueryable<KitchenDelivery> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(d => kitchenContext.StaffedKitchenIds.Contains(d.KitchenId));

    public static IQueryable<MaterialWriteOff> ApplyKitchenScope(this IQueryable<MaterialWriteOff> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(w => kitchenContext.StaffedKitchenIds.Contains(w.KitchenId));

    public static IQueryable<ProductionPlan> ApplyKitchenScope(this IQueryable<ProductionPlan> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(p => kitchenContext.StaffedKitchenIds.Contains(p.KitchenId));

    public static IQueryable<ProductionOrder> ApplyKitchenScope(this IQueryable<ProductionOrder> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(o => kitchenContext.StaffedKitchenIds.Contains(o.KitchenId));

    public static IQueryable<MealBatch> ApplyKitchenScope(this IQueryable<MealBatch> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(b => kitchenContext.StaffedKitchenIds.Contains(b.KitchenId));

    public static IQueryable<MealDistribution> ApplyKitchenScope(this IQueryable<MealDistribution> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(d => kitchenContext.StaffedKitchenIds.Contains(d.KitchenId));

    public static IQueryable<MealWaste> ApplyKitchenScope(this IQueryable<MealWaste> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(w => kitchenContext.StaffedKitchenIds.Contains(w.KitchenId));

    public static IQueryable<KitchenMaterialReturn> ApplyKitchenScope(this IQueryable<KitchenMaterialReturn> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(r => kitchenContext.StaffedKitchenIds.Contains(r.KitchenId));

    /// <summary><see cref="MealTransaction"/> carries no <c>KitchenId</c> of its own (it hangs off
    /// <see cref="MealBatch"/>, K1's own schema) - scoped through a join, matching Inventory's own
    /// shape wherever an entity reaches its warehouse only indirectly.
    /// <para>
    /// K2, AMS0002-exempt (matching <c>WarehouseScopeExtensions.ApplySupplierFilter(StockAdjustment,
    /// ...)</c>'s own identical INV-FIX-7/R12 precedent): this method IS a scope gate, not a
    /// caller of one - the join through <c>db.MealBatches</c> narrows by
    /// <c>kitchenContext.StaffedKitchenIds</c> directly, the same decision <c>HasAllKitchens</c>
    /// makes inline in every sibling overload above. The analyzer's own <c>CallsScopeGate</c>
    /// check looks for an INVOCATION of a named gate method, which a gate's own body has no
    /// reason to contain.
    /// </para>
    /// </summary>
#pragma warning disable AMS0002 // this method is the kitchen scope gate itself for MealTransaction - see doc comment above
    public static IQueryable<MealTransaction> ApplyKitchenScope(
        this IQueryable<MealTransaction> query, KitchenDbContext db, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(t => db.MealBatches.Any(b => b.Id == t.MealBatchId && kitchenContext.StaffedKitchenIds.Contains(b.KitchenId)));
#pragma warning restore AMS0002

    /// <summary>KX: extra materials are kitchen-scoped like every kitchen document (the kitchen side). An approver's reads
    /// go through <see cref="KitchenApprovalScope.ApplyKitchenApprovalScope"/> instead (C1).</summary>
    public static IQueryable<ProductionExtra> ApplyKitchenScope(this IQueryable<ProductionExtra> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(e => kitchenContext.StaffedKitchenIds.Contains(e.KitchenId));

    /// <summary>SE-A1: seasons are kitchen-scoped like every kitchen document.</summary>
    public static IQueryable<Season> ApplyKitchenScope(this IQueryable<Season> query, IKitchenContext kitchenContext) =>
        kitchenContext.HasAllKitchens
            ? query
            : query.Where(s => kitchenContext.StaffedKitchenIds.Contains(s.KitchenId));
}
