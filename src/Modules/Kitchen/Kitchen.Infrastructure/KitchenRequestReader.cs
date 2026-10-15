using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure.Extras;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>
/// K4. This is Inventory's own cross-kitchen picker - a Storekeeper/InventoryManager confirming a
/// <c>KitchenIssue</c> against a request, or browsing the open-requests list, needs to see
/// requests across every kitchen, not just ones they themselves staff (Inventory staff are never
/// <c>kit.KitchenStaff</c> rows). Mirrors <c>AccessRails</c>'s own "an org-wide question must
/// never be narrowed by scope" reasoning exactly - not a suppression added to dodge a real gap,
/// since nothing here is meant to be kitchen-scoped in the first place. Per-method pragmas, not a
/// class-wide one (the post-FIX-9 discipline: a future third method added to this class starts
/// unsuppressed like anywhere else in the module).
/// </summary>
internal sealed class KitchenRequestReader(KitchenDbContext db) : IKitchenRequestReader
{
#pragma warning disable AMS0002 // org-wide cross-kitchen picker for Inventory's own K5 handlers - see class doc comment above
    public async Task<IReadOnlyList<MaterialRequestSnapshot>> GetAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default)
    {
        List<HeaderRow> headers = await db.MaterialRequests.AsNoTracking()
            .Where(r => requestIds.Contains(r.Id))
            .Select(r => new HeaderRow(r.Id, r.Number, r.KitchenId, r.NeededBy, r.Status, r.Purpose, r.SourceExtraId))
            .ToListAsync(ct);

        List<LineRow> lines = await db.MaterialRequestLines.AsNoTracking()
            .Where(l => requestIds.Contains(l.RequestId))
            .Select(l => new LineRow(l.Id, l.RequestId, l.ProductId, l.RequestedQty, l.IssuedQty))
            .ToListAsync(ct);

        ILookup<Guid, LineRow> linesByRequest = lines.ToLookup(l => l.RequestId);
        IReadOnlyDictionary<Guid, Contracts.Requests.MaterialRequestExtraInfo> labels =
            await ExtraRequestLabels.GetAsync(db, headers.Select(h => h.SourceExtraId), ct);

        return [.. headers.Select(h => ToSnapshot(h, linesByRequest[h.Id], labels))];
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide cross-kitchen picker for Inventory's own K5 handlers - see class doc comment above
    public async Task<MaterialRequestPage> GetOpenPageAsync(Guid? kitchenId, int page, int pageSize, CancellationToken ct = default)
    {
        IQueryable<Domain.Requests.MaterialRequest> open = db.MaterialRequests
            .Where(r => r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued);
        if (kitchenId is { } id)
        {
            open = open.Where(r => r.KitchenId == id);
        }

        int totalCount = await open.CountAsync(ct);

        List<HeaderRow> headers = await open
            .OrderBy(r => r.NeededBy).ThenBy(r => r.Id)
            .Skip(page * pageSize).Take(pageSize)
            .Select(r => new HeaderRow(r.Id, r.Number, r.KitchenId, r.NeededBy, r.Status, r.Purpose, r.SourceExtraId))
            .ToListAsync(ct);

        Guid[] ids = [.. headers.Select(h => h.Id)];
        List<LineRow> lines = await db.MaterialRequestLines.AsNoTracking()
            .Where(l => ids.Contains(l.RequestId))
            .Select(l => new LineRow(l.Id, l.RequestId, l.ProductId, l.RequestedQty, l.IssuedQty))
            .ToListAsync(ct);
        ILookup<Guid, LineRow> linesByRequest = lines.ToLookup(l => l.RequestId);

        IReadOnlyDictionary<Guid, Contracts.Requests.MaterialRequestExtraInfo> labels =
            await ExtraRequestLabels.GetAsync(db, headers.Select(h => h.SourceExtraId), ct);

        List<MaterialRequestSnapshot> items = [.. headers.Select(h => ToSnapshot(h, linesByRequest[h.Id], labels))];
        return new MaterialRequestPage(items, totalCount);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide cross-kitchen count for Inventory's kitchen-store overview (its caller scoped the stores) - see class doc comment above
    public async Task<IReadOnlyDictionary<Guid, int>> CountOpenAsync(IReadOnlyCollection<Guid> kitchenIds, CancellationToken ct = default) =>
        kitchenIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await db.MaterialRequests
                .Where(r => kitchenIds.Contains(r.KitchenId)
                    && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued))
                .GroupBy(r => r.KitchenId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
#pragma warning restore AMS0002

    private static MaterialRequestSnapshot ToSnapshot(
        HeaderRow header, IEnumerable<LineRow> lines, IReadOnlyDictionary<Guid, Contracts.Requests.MaterialRequestExtraInfo> labels) =>
        new(
            header.Id, header.Number, header.KitchenId, header.NeededBy, header.Status.ToString(),
            [.. lines.Select(l => new MaterialRequestLineSnapshot(l.Id, l.ProductId, l.RequestedQty, l.IssuedQty))],
            ExtraRequestLabels.Purpose(header.Purpose), ExtraRequestLabels.For(labels, header.Purpose, header.SourceExtraId));

    private sealed record HeaderRow(
        Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, MaterialRequestStatus Status, MaterialRequestPurpose Purpose, Guid? SourceExtraId);

    private sealed record LineRow(Guid Id, Guid RequestId, Guid ProductId, decimal RequestedQty, decimal IssuedQty);
}
