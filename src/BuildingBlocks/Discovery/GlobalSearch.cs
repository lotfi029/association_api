namespace BuildingBlocks.Discovery;

/// <summary>DA-2: one hit of the global search — an id, its Arabic label, an optional Arabic detail line (a number, a
/// type) and, for documents, the kind the client routes by. Ids and Arabic text only; never a record's other fields.</summary>
public sealed record SearchHit(Guid Id, string LabelAr, string? DetailAr, string? Kind);

/// <summary>DA-2: the hits of one group (<c>employees</c>, <c>beneficiaries</c>, <c>suppliers</c>, <c>products</c>,
/// <c>documents</c>, <c>sponsorships</c>), labelled in Arabic.</summary>
public sealed record SearchGroup(string Key, string LabelAr, IReadOnlyList<SearchHit> Items);

/// <summary>DA-2: a module's contribution to <c>GET /api/search</c>. Each module implements it over its own data, returns
/// a group only when the caller holds that group's View permission, and narrows every group by the module's own scope
/// (employees by <c>ApplyScope</c>, documents by warehouse / kitchen / fund) — the aggregator never widens anything.</summary>
public interface IGlobalSearchSource
{
    Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default);
}
