using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Finance.Contracts;
using Finance.Contracts.Needs;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF: the needs of a query as <see cref="NeedDto"/>s - health-filtered (F4: a sensitive need is absent without
/// Members.Health), the amount null without Finance.Transactions.View (never 0), and a fixed number of commands whatever the
/// count: the needs, the families, the people, the tree, the source lines, one batched item read and one classify call
/// from Inventory, one expense-state read from Finance and one grouped «منتظرون على الصنف» count. <see cref="ReadAsync"/>
/// orders Draft first, then priority, then creation, then id (the family tab, D8 inside each status group); the board
/// (<see cref="NeedBoardQuery"/>) pages in its own order and calls <see cref="ProjectAsync"/>.</summary>
internal sealed class NeedView(BeneficiariesDbContext db, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses)
{
    public async Task<List<NeedDto>> ReadAsync(IQueryable<Need> needs, bool health, bool money, CancellationToken ct, NeedCaller? caller = null)
    {
        List<Need> rows = await Visible(db, needs, health).AsNoTracking()
            .OrderBy(n => n.Status == NeedStatus.Draft ? 0 : 1).ThenBy(n => n.Priority).ThenBy(n => n.CreatedAtUtc).ThenBy(n => n.Id)
            .ToListAsync(ct);
        return await ProjectAsync(rows, health, money, ct, caller);
    }

    /// <summary>F4: drops the needs under a sensitive root unless the caller holds Members.Health.</summary>
    public static IQueryable<Need> Visible(BeneficiariesDbContext db, IQueryable<Need> needs, bool health) =>
        health ? needs : needs.Where(n => !SensitiveNeeds.NeedIds(db).Contains(n.Id));

    /// <summary>A caller with only Needs.ViewMoney reads money needs; to them a stock need doesn't exist.</summary>
    public static IQueryable<Need> Readable(IQueryable<Need> needs, BuildingBlocks.ICurrentUser user) =>
        MoneyOnly(user) ? needs.Where(n => n.Kind == NeedKind.Finance) : needs;

    public static bool MoneyOnly(BuildingBlocks.ICurrentUser user) => !user.HasPermission(BeneficiariesPermissions.Beneficiaries.View);

    /// <summary>The rows (already health-filtered and ordered) as DTOs, with their live tags, «المتاح» and «منتظرون على
    /// الصنف».</summary>
    public async Task<List<NeedDto>> ProjectAsync(List<Need> rows, bool health, bool money, CancellationToken ct, NeedCaller? caller = null)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        NeedNames names = await NamesAsync(rows, ct);
        NeedSupplyClasses classes = await ClassifyAsync(supply, rows, ct);
        IReadOnlySet<Guid> financeDrafts = await FinanceDraftsAsync(expenses, rows, ct);
        Dictionary<Guid, int> waiting = await WaitingOnItemsAsync(db, rows, health, ct);
        return [.. rows.Select(n => Dto(n, names, money, classes, financeDrafts, waiting, caller))];
    }

    /// <summary>NWF N3/N4: the Draft Finance needs whose expense is still a Draft («بانتظار الإكمال») - one Finance read.</summary>
    public static async Task<IReadOnlySet<Guid>> FinanceDraftsAsync(INeedExpenseReader expenses, IEnumerable<Need> rows, CancellationToken ct)
    {
        Guid[] ids = [.. rows.Where(n => n.Kind == NeedKind.Finance && n.Status == NeedStatus.Draft).Select(n => n.Id)];
        return ids.Length == 0
            ? new HashSet<Guid>()
            : (await expenses.GetAsync(ids, ct)).Where(e => e.State == "Draft").Select(e => e.NeedId).ToHashSet();
    }

    /// <summary>06 "Tags at scale": <c>waitingOnItem</c> = the Draft inventory needs on the same item (index
    /// <c>IX_Needs_Item_Open</c>), one grouped count for the page; a hidden need is not counted for a caller without
    /// Members.Health.</summary>
    private static async Task<Dictionary<Guid, int>> WaitingOnItemsAsync(BeneficiariesDbContext db, List<Need> rows, bool health, CancellationToken ct)
    {
        Guid[] items = [.. rows.Where(n => n.Kind != NeedKind.Finance).Select(n => n.ItemId).OfType<Guid>().Distinct()];
        if (items.Length == 0)
        {
            return [];
        }

        IQueryable<Need> open = Visible(db, db.Needs.Where(n => n.Status == NeedStatus.Draft && n.Kind != NeedKind.Finance), health);
        var counts = await open.Where(n => n.ItemId != null && items.Contains(n.ItemId.Value))
            .GroupBy(n => n.ItemId!.Value).Select(g => new { Item = g.Key, Count = g.Count() }).ToListAsync(ct);
        return counts.ToDictionary(c => c.Item, c => c.Count);
    }

    private async Task<NeedNames> NamesAsync(List<Need> rows, CancellationToken ct)
    {
        Guid[] families = [.. rows.Select(n => n.FamilyId).Distinct()];
        Guid[] people = [.. rows.Select(n => n.BeneficiaryId).OfType<Guid>().Distinct()];
        Guid[] items = [.. rows.Select(n => n.ItemId).OfType<Guid>().Distinct()];
        var familyRows = await db.Families.AsNoTracking().Where(f => families.Contains(f.Id))
            .Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).ToListAsync(ct);
        Dictionary<Guid, string> persons = await db.Beneficiaries.AsNoTracking().Where(b => people.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        IReadOnlyList<ProductRef> itemRows = items.Length == 0 ? [] : await products.GetAsync(items, ct);
        Guid[] sources = [.. rows.Select(n => n.SourceExpenseLineId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> sourceTypes = sources.Length == 0 ? [] : await db.FamilyExpenses.AsNoTracking()
            .Where(l => sources.Contains(l.Id))
            .Join(db.ExpenseTypes, l => l.ExpenseTypeId, t => t.Id, (l, t) => new { l.Id, t.NameAr })
            .ToDictionaryAsync(x => x.Id, x => x.NameAr, ct);
        return new NeedNames(
            familyRows.ToDictionary(f => f.Id, f => (f.FamilyNumber, f.NameAr)), persons,
            itemRows.ToDictionary(i => i.Id), await NeedTreeIndex.LoadAsync(db, ct), sourceTypes);
    }

    private static NeedDto Dto(
        Need n, NeedNames names, bool money, NeedSupplyClasses classes, IReadOnlySet<Guid> financeDrafts, Dictionary<Guid, int> waiting,
        NeedCaller? caller)
    {
        (string number, string name) = names.Families.GetValueOrDefault(n.FamilyId, ("—", "—"));
        ProductRef? item = n.ItemId is Guid i ? names.Items.GetValueOrDefault(i) : null;
        NeedCategory? category = names.Tree.ById.GetValueOrDefault(n.CategoryId);
        NeedCategory? root = category is null ? null : names.Tree.Root(category);
        IReadOnlyList<string> missing = NeedReadiness.Missing(n);
        (NeedTurn Turn, NeedWaitsFor? WaitsFor)? turn = caller is null ? null : NeedTurns.Of(n, State(n, classes, financeDrafts), caller);
        return new NeedDto(
            n.Id, n.Number, n.FamilyId, number, name, n.BeneficiaryId, n.BeneficiaryId is Guid b ? names.People.GetValueOrDefault(b) : null,
            n.CategoryId, names.Tree.Name(n.CategoryId), names.Tree.Path(n.CategoryId), root?.Id ?? n.CategoryId, root?.IsSensitive == true,
            n.Kind.ToString(), NeedLabels.Ar(n.Kind), n.ItemId, item?.NameAr, item?.UnitNameAr, n.Quantity, n.WarehouseId,
            n.ReceiverName, n.ReceiverNationalId, n.ReceiverPhone, n.PeriodType?.ToString(), money ? n.Amount : null,
            n.AccountId, n.FundId, n.ExpenseCategoryId, n.Description, n.Priority.ToString(), NeedLabels.Ar(n.Priority), n.NeededBy,
            n.Status.ToString(), NeedLabels.Ar(n.Status), n.StatusDate, n.StatusReason, n.CompletedByDocType, n.CompletedByDocId,
            n.CompletedByDocNumber, n.Notes, n.CreatedAtUtc, Tags(n, missing, classes, financeDrafts), missing, Source(n, names),
            FreeQty(n, classes), n.Kind != NeedKind.Finance && n.ItemId is Guid w ? waiting.GetValueOrDefault(w) : null,
            turn?.Turn.ToString(), turn?.WaitsFor?.ToString());
    }

    public static NeedSupplyState State(Need n, NeedSupplyClasses c, IReadOnlySet<Guid> financeDrafts) =>
        new(c.Available.Contains(n.Id), c.AwaitingCompletion.Contains(n.Id) || financeDrafts.Contains(n.Id));

    /// <summary>What the caller may do with needs, by the permission of each route.</summary>
    public static NeedCaller Caller(BuildingBlocks.ICurrentUser user) => new(
        Issues: user.HasPermission(InventoryPermissions.StockEntries.Create),
        Lends: user.HasPermission(InventoryPermissions.Lending.Manage),
        Spends: user.HasPermission(FinancePermissions.Transactions.Create),
        Buys: user.HasPermission(InventoryPermissions.PurchaseOrders.Manage),
        Updates: user.HasPermission(BeneficiariesPermissions.Beneficiaries.Update),
        FinishesIssues: user.HasPermission(InventoryPermissions.StockEntries.Submit),
        FinishesExpenses: user.HasPermission(FinancePermissions.Transactions.Submit));

    /// <summary>«المتاح» of a Draft inventory need: free quantity (units for a lending) across every family warehouse (D7).</summary>
    private static decimal? FreeQty(Need n, NeedSupplyClasses classes) =>
        n.IsDraft && n.ItemId is Guid item && classes.Items.TryGetValue(item, out NeedItemSupply? s)
            ? n.Kind == NeedKind.Lending ? s.FreeUnits : s.FreeQty
            : null;

    /// <summary>NWF N2: «بيانات ناقصة» from the need itself; «متاح / غير متاح» (D6, D7), «قيد الشراء», «بانتظار الإكمال» and
    /// «مرتجع جزئيًا» from one <see cref="INeedSupplyReader.ClassifyAsync"/> call per page; «بانتظار الإكمال» of a Finance
    /// need from its Draft expense (N3).</summary>
    public static IReadOnlyList<string> Tags(Need n, IReadOnlyList<string> missing, NeedSupplyClasses c, IReadOnlySet<Guid> financeDrafts)
    {
        List<string> tags = [];
        if (NeedReadiness.Incomplete(n.IsDraft, missing))
        {
            tags.Add(NeedTagNames.Incomplete);
        }

        if (c.Available.Contains(n.Id))
        {
            tags.Add(NeedTagNames.Available);
        }

        if (c.Unavailable.Contains(n.Id))
        {
            tags.Add(NeedTagNames.Unavailable);
        }

        if (c.Buying.Contains(n.Id))
        {
            tags.Add(NeedTagNames.Buying);
        }

        if (c.AwaitingCompletion.Contains(n.Id) || financeDrafts.Contains(n.Id))
        {
            tags.Add(NeedTagNames.AwaitingCompletion);
        }

        if (c.PartlyReturned.Contains(n.Id))
        {
            tags.Add(NeedTagNames.PartlyReturned);
        }

        return tags;
    }

    /// <summary>The needs Inventory can say something about: a Draft issue / lending with an item and a quantity, and a
    /// Completed lending (its return state).</summary>
    public static Task<NeedSupplyClasses> ClassifyAsync(INeedSupplyReader supply, IEnumerable<Need> rows, CancellationToken ct) =>
        supply.ClassifyAsync([.. rows
            .Where(n => n.ItemId is not null && n.Quantity is > 0 && (n.Kind == NeedKind.Issue || n.Kind == NeedKind.Lending)
                && (n.Status == NeedStatus.Draft || n.Kind == NeedKind.Lending && n.Status == NeedStatus.Completed))
            .Select(n => new NeedSupplyInput(n.Id, n.Kind.ToString(), n.ItemId!.Value, n.Quantity!.Value))], ct);

    /// <summary>D27: the expense line the need came from, while that line still exists.</summary>
    private static NeedSourceExpenseLineDto? Source(Need n, NeedNames names) =>
        n.SourceExpenseLineId is Guid id && names.SourceTypes.TryGetValue(id, out string? type) ? new NeedSourceExpenseLineDto(id, type) : null;

    public static bool CanSeeMoney(BuildingBlocks.ICurrentUser user) => user.HasPermission(FinancePermissions.Transactions.View);

    private sealed record NeedNames(
        Dictionary<Guid, (string Number, string Name)> Families, Dictionary<Guid, string> People, Dictionary<Guid, ProductRef> Items,
        NeedTreeIndex Tree, Dictionary<Guid, string> SourceTypes);
}
