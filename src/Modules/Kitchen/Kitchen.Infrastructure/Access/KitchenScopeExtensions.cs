// PNK (owner, 2026-12-04): kitchens were removed, so these gates narrow nothing. They stay as named gates so every read of a
// kitchen set still passes one place, should a scope rule ever return.
#pragma warning disable IDE0060

using Kitchen.Contracts;
using Kitchen.Domain.Meals;

namespace Kitchen.Infrastructure.Access;

/// <summary>The kitchen scope gates - each returns the query unchanged (production without kitchens is org-wide).</summary>
internal static class KitchenScopeExtensions
{
    public static IQueryable<T> ApplyKitchenScope<T>(this IQueryable<T> query, IKitchenContext kitchenContext)
        where T : class => query;

    public static IQueryable<MealTransaction> ApplyKitchenScope(
        this IQueryable<MealTransaction> query, KitchenDbContext db, IKitchenContext kitchenContext) => query;

    /// <summary>KX: the approver's read of extras - every extra (no kitchens to narrow by).</summary>
    public static IQueryable<T> ApplyKitchenApprovalScope<T>(
        this IQueryable<T> query, IKitchenContext kitchenContext, BuildingBlocks.ICurrentUser currentUser)
        where T : class => query;
}
