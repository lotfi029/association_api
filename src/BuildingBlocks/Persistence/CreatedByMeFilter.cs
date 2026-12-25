using System.Linq.Expressions;

namespace BuildingBlocks.Persistence;

/// <summary>
/// OP-120: the one <c>createdByMe</c> filter of the lists. The person is always the signed-in caller
/// (<see cref="ICurrentUser.UserId"/>), never a value of the request.
/// </summary>
public static class CreatedByMeFilter
{
    /// <summary>
    /// With <paramref name="createdByMe"/> true, keeps the rows whose <paramref name="creator"/> is the caller; otherwise the
    /// rows as they are. A caller whose id is not a GUID gets no rows - never every row, and never the rows with no creator
    /// (comparing with a null id would be translated to <c>IS NULL</c>). Call it beside the list's scope gate, before the
    /// count and the page.
    /// </summary>
    public static IQueryable<T> WhereCreatedByMe<T>(
        this IQueryable<T> rows, bool? createdByMe, ICurrentUser currentUser, Expression<Func<T, Guid?>> creator)
    {
        if (createdByMe != true)
        {
            return rows;
        }

        if (!Guid.TryParse(currentUser.UserId, out Guid id))
        {
            return rows.Where(_ => false);
        }

        // Read through a closure, so EF sends the id as a parameter and keeps one query plan for every caller.
        Guid? me = id;
        Expression<Func<Guid?>> caller = () => me;
        return rows.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(creator.Body, caller.Body), creator.Parameters));
    }
}
