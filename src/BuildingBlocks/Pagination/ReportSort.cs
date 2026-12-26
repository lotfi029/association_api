using System.Linq.Expressions;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace BuildingBlocks.Pagination;

/// <summary>
/// The optional <c>sort</c> of a paged report: <c>key</c> is ascending, <c>-key</c> descending; the keys are the web's column
/// keys. With no sort a report keeps its own order. The rules every sorted report keeps, in memory or in SQL:
/// <list type="bullet">
/// <item>it orders every row, before the page is cut, and the export of the same route follows it;</item>
/// <item>a row without a value comes last in both directions;</item>
/// <item>equal rows stay in the report's own order, which ends on a unique key;</item>
/// <item>a status, kind or reason sorts by the Arabic word shown;</item>
/// <item>a value the caller may not see never orders the rows: the report keeps its own order.</item>
/// </list>
/// </summary>
public sealed record ReportSort(string Key, bool Descending)
{
    public static ReportSort? Parse(string? sort) =>
        sort is null ? null : sort.StartsWith('-') ? new(sort[1..], true) : new(sort, false);
}

/// <summary>The sortable columns of a report whose handler holds every row: the web's column key and the value the column
/// shows. The same object gives the validator its keys.</summary>
public sealed class SortColumns<T>() : Dictionary<string, Func<T, IComparable?>>(StringComparer.Ordinal);

/// <summary>A record's id and its Arabic name, all that <see cref="ReportSorting.OrderByNameAsync"/> reads of it.</summary>
public sealed record SortName(Guid Id, string? Name);

public static class ReportSorting
{
    /// <summary>400 for a key that is unknown or empty, naming the allowed ones.</summary>
    public static void ApplySortRules<T>(this AbstractValidator<T> validator, Expression<Func<T, string?>> sort, IReadOnlyCollection<string> keys) =>
        validator.RuleFor(sort).Must(s => ReportSort.Parse(s) is not { } by || keys.Contains(by.Key, StringComparer.Ordinal))
            .WithMessage($"الترتيب المتاح: {string.Join(" أو ", keys)}، وعلامة - قبل الاسم للترتيب التنازلي.");

    /// <summary>In memory: <paramref name="rows"/>, already in the report's own order, by the chosen column.</summary>
    public static IReadOnlyList<T> Sort<T>(this IReadOnlyList<T> rows, SortColumns<T> columns, string? sort) =>
        ReportSort.Parse(sort) is { } by && columns.TryGetValue(by.Key, out Func<T, IComparable?>? valueOf)
            ? rows.SortBy(valueOf, by.Descending)
            : rows;

    /// <summary>In memory, by one value: text through <see cref="SortText.Key"/>, anything else as it compares.</summary>
    public static IReadOnlyList<T> SortBy<T>(this IReadOnlyList<T> rows, Func<T, IComparable?> valueOf, bool descending)
    {
        static IComparable? Comparable(IComparable? value) => value is string text ? SortText.Key(text) : value;

        IOrderedEnumerable<(T Row, IComparable? Value)> known = rows.Select(r => (Row: r, Value: Comparable(valueOf(r)))).OrderBy(x => x.Value is null);
        return [.. (descending ? known.ThenByDescending(x => x.Value, Values) : known.ThenBy(x => x.Value, Values)).Select(x => x.Row)];
    }

    /// <summary>In SQL: by <paramref name="key"/>. A document's number compares by its column's collation; a name goes through
    /// <see cref="OrderByNameAsync"/>, which puts 9 before 10. Postgres puts nulls first when descending, so a key that can be
    /// null is ordered by "is null" before its value. The caller adds the report's own order after it (<c>ThenBy</c> …), down to
    /// the unique key.</summary>
    public static IOrderedQueryable<T> OrderBySort<T, TKey>(this IQueryable<T> query, Expression<Func<T, TKey>> key, bool descending)
    {
        if (default(TKey) is not null)
        {
            return descending ? query.OrderByDescending(key) : query.OrderBy(key);
        }

        var isNull = Expression.Lambda<Func<T, bool>>(Expression.Equal(key.Body, Expression.Constant(null, typeof(TKey))), key.Parameters);
        return query.OrderBy(isNull).ThenBySort(key, descending);
    }

    /// <summary>In SQL: a second part of the same column, in the same direction. Its value is never null.</summary>
    public static IOrderedQueryable<T> ThenBySort<T, TKey>(this IOrderedQueryable<T> query, Expression<Func<T, TKey>> key, bool descending) =>
        descending ? query.ThenByDescending(key) : query.ThenBy(key);

    /// <summary>In SQL: the place of an enum column's Arabic word among the words, as a CASE for <see cref="OrderBySort"/>;
    /// null for a null column or a value with no word.</summary>
    public static Expression<Func<T, int?>> WordOrder<T, TEnum>(Expression<Func<T, TEnum?>> column, Func<TEnum, string> word)
        where TEnum : struct, Enum
    {
        var words = Enum.GetValues<TEnum>().Select(value => (Value: value, Key: SortText.Key(word(value)))).Where(x => x.Key is not null).ToList();
        string?[] order = [.. words.Select(x => x.Key).Distinct().Order(StringComparer.Ordinal)];
        Expression place = Expression.Constant(null, typeof(int?));
        foreach ((TEnum value, string? key) in words)
        {
            place = Expression.Condition(
                Expression.Equal(column.Body, Expression.Constant(value, typeof(TEnum?))),
                Expression.Constant(Array.IndexOf(order, key), typeof(int?)), place);
        }

        return Expression.Lambda<Func<T, int?>>(place, column.Parameters);
    }

    /// <summary>In SQL: by the Arabic word of an enum column (<see cref="WordOrder"/>), for a query whose row is a join.</summary>
    public static IOrderedQueryable<T> OrderByWord<T, TEnum>(
        this IQueryable<T> query, Expression<Func<T, TEnum?>> column, Func<TEnum, string> word, bool descending)
        where TEnum : struct, Enum => query.OrderBySort(WordOrder(column, word), descending);

    /// <summary>In SQL: by the name of the record that <paramref name="id"/> points at, for a short list of records.
    /// <paramref name="names"/> is read once and put in order by <see cref="SortText.Key"/>, and the query orders by the place
    /// found there: equal keys share one; no id, no record and no name have none.</summary>
    public static async Task<IOrderedQueryable<T>> OrderByNameAsync<T>(
        this IQueryable<T> query, Expression<Func<T, Guid?>> id, IQueryable<SortName> names, bool descending, CancellationToken ct)
    {
        List<SortName> read = await names.AsNoTracking().ToListAsync(ct);
        var ordered = read.GroupBy(n => SortText.Key(n.Name)).Where(g => g.Key is not null).OrderBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany((g, place) => g.Select(n => (n.Id, Place: place))).ToList();
        // Captured, so EF sends the two arrays as parameters. An id that is not there reads outside the array: null.
        Guid?[] ids = [.. ordered.Select(x => (Guid?)x.Id)];
        int?[] places = [.. ordered.Select(x => (int?)x.Place)];
        Expression<Func<Guid?, int?>> placeOf = x => places[Array.IndexOf(ids, x)];
        Expression body = ReplacingExpressionVisitor.Replace(placeOf.Parameters[0], id.Body, placeOf.Body);
        return query.OrderBySort(Expression.Lambda<Func<T, int?>>(body, id.Parameters), descending);
    }

    /// <summary>A page whose ids were sorted in memory: the loaded <paramref name="rows"/> in the order of those ids.</summary>
    public static PagedList<T> InOrder<T>(this PagedList<Guid> ids, IEnumerable<T> rows, Func<T, Guid> idOf) =>
        new([.. ids.Join(rows, id => id, idOf, (_, row) => row)], ids.TotalCount);

    private static readonly Comparer<IComparable?> Values = Comparer<IComparable?>.Create((a, b) =>
        a is string x && b is string y ? string.CompareOrdinal(x, y) : Comparer<IComparable>.Default.Compare(a, b));
}

/// <summary>
/// The one rule for text sorted in memory. A culture comparer is not used: Windows and Linux order Arabic differently
/// (see <c>Parties/Reads.cs</c>). The text is folded to a key and the keys compare ordinally, which is the alphabet's own order:
/// no tashkeel or tatweel; أ إ آ ٱ as ا; ؤ and ئ as ء, ى as ي and ة as ت, as the web's Arabic order has them; no case; single
/// spaces; a number by its value («مخزن 2» before «مخزن 10»), Arabic digits as Latin ones.
/// </summary>
public static class SortText
{
    /// <summary>Wide enough for a national id; a longer run of digits compares as text.</summary>
    private const int NumberWidth = 20;

    /// <summary>The key of <paramref name="text"/>; null when it says nothing (empty, or the «—» of a missing value).</summary>
    public static string? Key(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "—")
        {
            return null;
        }

        var key = new StringBuilder(text.Length);
        var digits = new StringBuilder();
        foreach (char c in text)
        {
            if (char.IsDigit(c))
            {
                digits.Append((char)('0' + char.GetNumericValue(c)));
                continue;
            }

            Flush(key, digits);
            if (char.IsWhiteSpace(c))
            {
                if (key.Length > 0 && key[^1] != ' ')
                {
                    key.Append(' ');
                }
            }
            else if (c is not ('\u0640' or >= '\u064B' and <= '\u065F' or '\u0670'))
            {
                key.Append(Fold(c));
            }
        }

        Flush(key, digits);
        return key.ToString().TrimEnd();
    }

    private static void Flush(StringBuilder key, StringBuilder digits)
    {
        if (digits.Length > 0)
        {
            key.Append(digits.ToString().TrimStart('0').PadLeft(NumberWidth, '0'));
            digits.Clear();
        }
    }

    private static char Fold(char c) => c switch
    {
        'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
        'ؤ' or 'ئ' => 'ء',
        'ى' => 'ي',
        'ة' => 'ت',
        _ => char.ToLowerInvariant(c),
    };
}
