using BuildingBlocks.Discovery;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using SharedKernel;

namespace Api.Discovery;

/// <summary>DA-2 response: the query as searched and the non-empty groups in a fixed order.</summary>
public sealed record SearchResponse(string Query, IReadOnlyList<SearchGroup> Groups);

/// <summary>DA-3 response row: when, who (Arabic name, or null for a system event), what (Arabic) and the client path.</summary>
public sealed record ActivityItem(DateTime AtUtc, string? ActorNameAr, string TextAr, string Link);

/// <summary>
/// DA-2 / DA-3 (association_web design v2, D-2a/b) — the two reads that span modules, hosted here because no module owns
/// them: each module contributes through <see cref="IGlobalSearchSource"/> / <see cref="IRecentActivitySource"/>, and each
/// source applies its own View permission and scope (so the route needs only an authenticated caller; a caller with no
/// readable source gets empty results, never another module's rows). Nothing here reads a module's data directly.
/// </summary>
internal static class DiscoveryEndpoints
{
    /// <summary>The group order of the response (a module's groups merge under one key, e.g. «المستندات»).</summary>
    private static readonly string[] GroupOrder = ["employees", "beneficiaries", "suppliers", "products", "documents", "sponsorships"];

    /// <summary>q shorter than 2 or longer than 100 characters (the resx key; Arabic in <c>ErrorMessages.resx</c>).</summary>
    private static readonly Error SearchQueryLength = Error.BadRequest("Search.QueryLength", "The search text must be 2 to 100 characters.");

    public static void MapDiscoveryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search", async (IEnumerable<IGlobalSearchSource> sources, CancellationToken ct, string? q = null, int take = 5) =>
        {
            string text = (q ?? string.Empty).Trim();
            if (text.Length < 2 || text.Length > 100)
            {
                return Result.Failure(SearchQueryLength).ToProblem();
            }

            int perGroup = Math.Clamp(take, 1, 5);
            var merged = new Dictionary<string, (string LabelAr, List<SearchHit> Items)>();
            foreach (IGlobalSearchSource source in sources)
            {
                foreach (SearchGroup group in await source.SearchAsync(text, perGroup, ct))
                {
                    if (!merged.TryGetValue(group.Key, out (string LabelAr, List<SearchHit> Items) entry))
                    {
                        entry = (group.LabelAr, []);
                        merged[group.Key] = entry;
                    }

                    entry.Items.AddRange(group.Items);
                }
            }

            var groups = GroupOrder
                .Concat(merged.Keys.Except(GroupOrder))
                .Where(merged.ContainsKey)
                .Select(key => new SearchGroup(key, merged[key].LabelAr, merged[key].Items.Take(perGroup).ToList()))
                .Where(g => g.Items.Count > 0)
                .ToList();
            return Results.Ok(new SearchResponse(text, groups));
        })
        .WithTags("Discovery")
        .RequireAuthorization();

        app.MapGet("/api/activity", async (
            IEnumerable<IRecentActivitySource> sources, IEmployeeDirectory employees, CancellationToken ct, int take = 10) =>
        {
            int limit = Math.Clamp(take, 1, 50);
            var entries = new List<ActivityEntry>();
            foreach (IRecentActivitySource source in sources)
            {
                entries.AddRange(await source.RecentAsync(limit, ct));
            }

            var latest = entries.OrderByDescending(e => e.AtUtc).Take(limit).ToList();
            Guid[] actorIds = latest.Where(e => e.ActorEmployeeId is not null).Select(e => e.ActorEmployeeId!.Value).Distinct().ToArray();
            Dictionary<Guid, string> names = actorIds.Length == 0
                ? []
                : (await employees.GetAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

            return Results.Ok(latest
                .Select(e => new ActivityItem(e.AtUtc, e.ActorEmployeeId is { } id ? names.GetValueOrDefault(id) : null, e.TextAr, e.Link))
                .ToList());
        })
        .WithTags("Discovery")
        .RequireAuthorization();
    }
}
