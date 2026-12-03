// KST (2026-12-03): kitchen staff were removed, so these gates no longer narrow by kitchen. They keep their parameters
// (hundreds of call sites, and AMS0002 recognises them by name) - the unused ones are deliberate.
#pragma warning disable IDE0060

using Kitchen.Contracts;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Domain.Seasons;

namespace Kitchen.Infrastructure.Access;

/// <summary>
/// The kitchen scope gates. KST (owner, 2026-12-03): kitchen staff were removed, so every caller holding the route's
/// kitchen permission sees every kitchen - each overload returns the query unchanged. They stay as named gates so every
/// read of a watched kitchen set still passes one place (AMS0002), should a scope rule ever return.
/// </summary>
internal static class KitchenScopeExtensions
{
    /// <summary>KV2: every kitchen header (<see cref="IKitchenScoped"/>) goes through one generic overload.</summary>
    public static IQueryable<T> ApplyKitchenScope<T>(this IQueryable<T> query, IKitchenContext kitchenContext)
        where T : class, IKitchenScoped => query;

#pragma warning disable AMS0002 // this method is the kitchen scope gate itself for MealTransaction - see doc comment above
    public static IQueryable<MealTransaction> ApplyKitchenScope(
        this IQueryable<MealTransaction> query, KitchenDbContext db, IKitchenContext kitchenContext) => query;
#pragma warning restore AMS0002

    public static IQueryable<ProductionExtra> ApplyKitchenScope(this IQueryable<ProductionExtra> query, IKitchenContext kitchenContext) => query;

    public static IQueryable<Season> ApplyKitchenScope(this IQueryable<Season> query, IKitchenContext kitchenContext) => query;

    /// <summary>KV2-K9: the deletion log (master deletes with <c>Guid.Empty</c> included - every reader is org-wide since KST).</summary>
    public static IQueryable<Domain.Deletion.DeletionLog> ApplyKitchenScope(this IQueryable<Domain.Deletion.DeletionLog> query, IKitchenContext kitchenContext) => query;
}
