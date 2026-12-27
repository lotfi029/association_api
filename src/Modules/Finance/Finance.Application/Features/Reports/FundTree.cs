using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Microsoft.EntityFrameworkCore;

namespace Finance.Application.Features.Reports;

/// <summary>One line of a report by fund. <paramref name="With"/>: the funds whose figures the line adds up - itself, and the pockets inside
/// it. <paramref name="ParentId"/> is set only when the parent has a line too: such a line is inside the parent's, never added to a total
/// again.</summary>
internal sealed record FundLine(Guid Id, string NameAr, FundKind Kind, bool IsActive, Guid? ParentId, Guid[] With);

/// <summary>«صندوق الكفالات» reads as one fund with one total, and each program's pocket stands under it. The one place that puts the funds
/// of a report in that order.</summary>
internal static class FundTree
{
    /// <summary>The lines of <paramref name="funds"/>, in its order, each fund followed by its pockets by code. The caller scopes the
    /// query.</summary>
    public static async Task<List<FundLine>> ListAsync(IOrderedQueryable<Fund> funds, CancellationToken ct)
    {
        var rows = await funds.Select(f => new { f.Id, f.Code, f.NameAr, f.Kind, f.IsActive, f.ParentFundId }).ToListAsync(ct);
        HashSet<Guid> listed = [.. rows.Select(r => r.Id)];
        return [.. rows.Where(r => r.ParentFundId is not Guid parent || !listed.Contains(parent)).SelectMany(r =>
        {
            var pockets = rows.Where(p => p.ParentFundId == r.Id).OrderBy(p => p.Code, StringComparer.Ordinal).ToList();
            FundLine own = new(r.Id, r.NameAr, r.Kind, r.IsActive, null, [r.Id, .. pockets.Select(p => p.Id)]);
            return pockets.Select(p => new FundLine(p.Id, p.NameAr, p.Kind, p.IsActive, r.Id, [p.Id])).Prepend(own);
        })];
    }
}
