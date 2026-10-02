using System.Collections;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Pagination;

/// <summary>
/// RV6 (INV-F7, KIT-M3, FIN-F6; review decision 5): OPTIONAL paging for a list that returns a bare array. The list stays a
/// list - it serializes as a JSON array exactly as before - and carries the total so the endpoint can write
/// <c>X-Total-Count</c>. With no <c>page</c> the whole list comes back, as today, so nothing in the web breaks or is
/// truncated; with <c>page</c>/<c>pageSize</c> (0-based page, size ≤ <see cref="MaxPageSize"/>) only that slice is read.
/// Making paging mandatory comes after the web adopts it (a recorded web follow-up).
/// </summary>
public sealed class PagedList<T>(IReadOnlyList<T> items, int totalCount) : IReadOnlyList<T>, ITotalCount
{
    public int TotalCount { get; } = totalCount;

    public int Count => items.Count;

    public T this[int index] => items[index];

    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>The total behind a <see cref="PagedList{T}"/> - what the endpoint writes as <c>X-Total-Count</c>.</summary>
public interface ITotalCount
{
    int TotalCount { get; }
}

public static class OptionalPaging
{
    /// <summary>Review decision 5: the largest page a caller may ask for.</summary>
    public const int MaxPageSize = 500;

    /// <summary>The page size when <c>page</c> is given without <c>pageSize</c>.</summary>
    public const int DefaultPageSize = 50;

    /// <summary>Reads the whole (already ordered) query when <paramref name="page"/> is null, else one slice and the
    /// total. The ordering must end on a unique key, or a row can move between pages.</summary>
    public static async Task<PagedList<T>> ToPagedListAsync<T>(this IQueryable<T> query, int? page, int? pageSize, CancellationToken ct)
    {
        if (page is null)
        {
            List<T> all = await query.ToListAsync(ct);
            return new PagedList<T>(all, all.Count);
        }

        int size = pageSize ?? DefaultPageSize;
        int total = await query.CountAsync(ct);
        List<T> items = await query.Skip(page.Value * size).Take(size).ToListAsync(ct);
        return new PagedList<T>(items, total);
    }

    /// <summary>The in-memory counterpart, for a list a handler had to finish in memory (an untranslatable sort).</summary>
    public static PagedList<T> ToPagedList<T>(this IReadOnlyList<T> list, int? page, int? pageSize)
    {
        if (page is null)
        {
            return new PagedList<T>(list, list.Count);
        }

        int size = pageSize ?? DefaultPageSize;
        return new PagedList<T>([.. list.Skip(page.Value * size).Take(size)], list.Count);
    }
}
