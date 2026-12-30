using Beneficiaries.Application.Features.Needs;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Finance.Contracts.Needs;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features;

/// <summary>What the families list and the family file say first: what the family waits for now, and when it last got something.
/// A fixed number of commands for a page of families, whatever its size.</summary>
internal sealed class FamilyNow(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses,
    IEnumerable<IFamilyAidReader> aid)
{
    /// <summary>The families with an open need waiting for this caller (the needs page's «الآن» and «خطوة مني»).</summary>
    public async Task<Guid[]> WaitingOnCallerAsync(CancellationToken ct)
    {
        IQueryable<Need> open = NeedView.Visible(db, db.Needs, currentUser.HasHealth()).Where(n => n.Status == NeedStatus.Draft);
        NeedTagSets sets = await NeedBoardQuery.TagSetsAsync(open, supply, expenses, NeedView.Caller(currentUser), ct);
        Guid[] mine = [.. sets.Turns[NeedTurnNames.Now], .. sets.Turns[NeedTurnNames.Step]];
        return mine.Length == 0 ? [] : await db.Needs.Where(n => mine.Contains(n.Id)).Select(n => n.FamilyId).Distinct().ToArrayAsync(ct);
    }

    public async Task<IReadOnlyList<FamilySummary>> FillAsync(IReadOnlyList<FamilySummary> families, CancellationToken ct)
    {
        if (families.Count == 0)
        {
            return families;
        }

        Guid[] ids = [.. families.Select(f => f.Id)];
        bool health = currentUser.HasHealth();
        List<NeedDto> open = await new NeedView(db, products, supply, expenses).ReadAsync(
            db.Needs.Where(n => ids.Contains(n.FamilyId) && n.Status == NeedStatus.Draft), health, money: false, ct, NeedView.Caller(currentUser));

        // ReadAsync already orders by priority, then the oldest; OrderBy is stable.
        var next = open.GroupBy(n => n.FamilyId)
            .ToDictionary(g => g.Key, g => g.OrderBy(n => Enum.Parse<NeedTurn>(n.Turn!)).First());
        Dictionary<Guid, DateOnly> last = await LastAidAsync(ids, health, ct);
        return [.. families.Select(f => f with
        {
            NextNeed = next.TryGetValue(f.Id, out NeedDto? n)
                ? new FamilyNextNeed(n.Id, n.Number, n.ItemNameAr ?? n.CategoryAr, n.Kind, n.Turn!, n.WaitsFor, n.Tags, n.Missing)
                : null,
            LastAidOn = last.TryGetValue(f.Id, out DateOnly on) ? on : null,
        })];
    }

    /// <summary>The latest date over every module, with what a family merged into this one got before.</summary>
    private async Task<Dictionary<Guid, DateOnly>> LastAidAsync(Guid[] ids, bool health, CancellationToken ct)
    {
        var merged = await db.Families.Where(f => f.MergedIntoId != null && ids.Contains(f.MergedIntoId.Value))
            .Select(f => new { f.Id, Into = f.MergedIntoId!.Value }).ToListAsync(ct);
        Guid[] all = [.. ids.Union(merged.Select(m => m.Id))];

        // A payment for several families names none of them as its payee, so a paid need says it itself.
        List<KeyValuePair<Guid, DateOnly>> dates = [.. (await NeedView.Visible(db, db.Needs, health)
                .Where(n => all.Contains(n.FamilyId) && n.Kind == NeedKind.Finance && n.Status == NeedStatus.Completed)
                .GroupBy(n => n.FamilyId).Select(g => new { g.Key, On = g.Max(n => n.StatusDate) }).ToListAsync(ct))
            .Select(x => KeyValuePair.Create(x.Key, x.On))];
        foreach (IFamilyAidReader reader in aid)
        {
            dates.AddRange(await reader.LastAidAsync(all, ct));
        }

        var last = dates.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Max(x => x.Value));
        foreach (var family in merged.Where(m => last.ContainsKey(m.Id)).GroupBy(m => m.Into))
        {
            DateOnly before = family.Max(m => last[m.Id]);
            last[family.Key] = last.TryGetValue(family.Key, out DateOnly own) && own > before ? own : before;
        }

        return last;
    }
}
