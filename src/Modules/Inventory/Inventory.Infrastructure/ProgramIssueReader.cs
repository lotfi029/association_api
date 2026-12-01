using Inventory.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>SE-3: one query for every group id; the newest live document per group wins (a cancelled issue stays visible).</summary>
internal sealed class ProgramIssueReader(InventoryDbContext db) : IProgramIssueReader
{
    public const string RefType = "ProgramOrder";
    public const string DonationRefType = "ProgramDonation";

#pragma warning disable AMS0002 // SE-3: org-wide by design - Finance names only its own program orders' group ids; number and status only.
    public Task<IReadOnlyList<ProgramIssueRef>> GetAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken ct = default) =>
        ReadAsync(RefType, groupIds, ct);

    public Task<IReadOnlyList<ProgramIssueRef>> GetDonationsAsync(IReadOnlyCollection<Guid> contributionIds, CancellationToken ct = default) =>
        ReadAsync(DonationRefType, contributionIds, ct);

    public Task<IReadOnlyList<ProgramIssueRef>> GetByTypeAsync(string refType, IReadOnlyCollection<Guid> groupIds, CancellationToken ct = default) =>
        ReadAsync(refType, groupIds, ct);

    private async Task<IReadOnlyList<ProgramIssueRef>> ReadAsync(string refType, IReadOnlyCollection<Guid> groupIds, CancellationToken ct)
    {
        if (groupIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. groupIds.Distinct()];
        var rows = await db.StockDocuments.AsNoTracking()
            .Where(d => d.ExternalRefType == refType && d.ExternalRefId != null && ids.Contains(d.ExternalRefId.Value))
            .Select(d => new { GroupId = d.ExternalRefId!.Value, d.Id, d.Number, d.Status, d.CreatedAtUtc })
            .ToListAsync(ct);
        return [.. rows.GroupBy(r => r.GroupId)
            .Select(g => g.OrderBy(r => r.Status == DocStatus.Cancelled ? 1 : 0).ThenByDescending(r => r.CreatedAtUtc).First())
            .Select(r => new ProgramIssueRef(r.GroupId, r.Id, r.Number, r.Status.ToString()))];
    }
#pragma warning restore AMS0002
}
