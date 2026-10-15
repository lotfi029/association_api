using System.Linq.Expressions;
using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure.Access;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KXF-5 (W1, W2): the one definition of an extra that "needs action" - approved, its purchase order cancelled (C5), and not
/// yet resolved by a reduce (<see cref="ProductionExtra.SourceResolvedAtUtc"/>). The badge's <c>needsAction</c>, the
/// dashboard's <c>extrasPurchaseCancelled</c> / <c>extrasNeedingAction</c> and the list's <c>status=needsAction</c> all go
/// through <see cref="Apply"/>, so their counts agree. Needs action is the kitchen's job: it is narrowed by the staff kitchen
/// scope (<c>ApplyKitchenScope</c>), never by the approver's org-wide scope.
/// </summary>
internal static class ExtraNeedsAction
{
    public static readonly Expression<Func<ProductionExtra, bool>> Predicate = e =>
        e.Status == ExtraStatus.Approved
        && e.SourceStatus == ExtraSourceStatus.PurchaseCancelled
        && e.SourceResolvedAtUtc == null;

    public static IQueryable<ProductionExtra> Apply(IQueryable<ProductionExtra> query, IKitchenContext kitchenContext) =>
        query.ApplyKitchenScope(kitchenContext).Where(Predicate);
}
