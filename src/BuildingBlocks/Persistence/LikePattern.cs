namespace BuildingBlocks.Persistence;

/// <summary>
/// B1. Builds a safe `ILIKE` "contains" pattern from free-text user input, shared by every
/// reference-lookup search this session adds (Hr's own employee directory, Inventory's product
/// directory, Beneficiaries' directory) so the escaping logic exists in exactly one place rather
/// than being duplicated three times inline.
/// <para>
/// <c>EF.Functions.ILike</c>'s pattern argument is not escaped on its own - a caller that builds
/// <c>$"%{search}%"</c> directly and passes it straight to <c>ILike</c> lets <c>%</c>/<c>_</c>
/// behave as wildcards inside the USER'S OWN text: searching "50%" would match everything, since
/// the trailing `%` is itself a wildcard, not a literal percent sign. <see cref="Contains"/> escapes
/// the three characters PostgreSQL's `LIKE`/`ILIKE` treat specially - `\`, `%`, `_` - before
/// wrapping the term, and every caller must then pass <see cref="EscapeChar"/> as `ILike`'s third
/// argument so Postgres actually honours those escapes instead of treating the now-doubled
/// backslashes as literal characters.
/// </para>
/// </summary>
public static class LikePattern
{
    /// <summary>The escape character passed as <c>EF.Functions.ILike</c>'s third argument - must
    /// be used together with <see cref="Contains"/>'s own escaping, never one without the
    /// other.</summary>
    public const string EscapeChar = "\\";

    /// <summary>
    /// Trims <paramref name="term"/> first; if nothing is left, returns <c>null</c> - the caller's
    /// own convention is "no filter", i.e. skip the `Where` clause entirely and go straight to
    /// `OrderBy(...).Take(...)`. Otherwise escapes `\`, `%` and `_`, in that order (escaping `\`
    /// first, so the backslashes just inserted to escape `%`/`_` are never themselves re-escaped),
    /// and wraps the result in `%...%` for a "contains" match.
    /// </summary>
    public static string? Contains(string? term)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return null;
        }

        string escaped = term.Trim()
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");

        return $"%{escaped}%";
    }
}
