using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Finance.Contracts;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF: the needs of a query as <see cref="NeedDto"/>s - health-filtered (F4: a sensitive need is absent without
/// Members.Health), the amount null without Finance.Transactions.View (never 0), and a fixed number of commands whatever the
/// count: the needs, the families, the people, the tree, and one batched item read from Inventory. Order: Draft first, then
/// priority, then creation, then id (the dashboard's order, D8, inside each status group).</summary>
internal sealed class NeedView(BeneficiariesDbContext db, IProductDirectory products, INeedSupplyReader supply)
{
    public async Task<List<NeedDto>> ReadAsync(IQueryable<Need> needs, bool health, bool money, CancellationToken ct)
    {
        if (!health)
        {
            needs = needs.Where(n => !SensitiveNeeds.NeedIds(db).Contains(n.Id));
        }

        List<Need> rows = await needs.AsNoTracking()
            .OrderBy(n => n.Status == NeedStatus.Draft ? 0 : 1).ThenBy(n => n.Priority).ThenBy(n => n.CreatedAtUtc).ThenBy(n => n.Id)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        NeedNames names = await NamesAsync(rows, ct);
        NeedSupplyClasses classes = await ClassifyAsync(supply, rows, ct);
        return [.. rows.Select(n => Dto(n, names, money, classes))];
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

    private static NeedDto Dto(Need n, NeedNames names, bool money, NeedSupplyClasses classes)
    {
        (string number, string name) = names.Families.GetValueOrDefault(n.FamilyId, ("—", "—"));
        ProductRef? item = n.ItemId is Guid i ? names.Items.GetValueOrDefault(i) : null;
        NeedCategory? category = names.Tree.ById.GetValueOrDefault(n.CategoryId);
        NeedCategory? root = category is null ? null : names.Tree.Root(category);
        IReadOnlyList<string> missing = NeedReadiness.Missing(n);
        return new NeedDto(
            n.Id, n.Number, n.FamilyId, number, name, n.BeneficiaryId, n.BeneficiaryId is Guid b ? names.People.GetValueOrDefault(b) : null,
            n.CategoryId, names.Tree.Name(n.CategoryId), names.Tree.Path(n.CategoryId), root?.Id ?? n.CategoryId, root?.IsSensitive == true,
            n.Kind.ToString(), NeedLabels.Ar(n.Kind), n.ItemId, item?.NameAr, item?.UnitNameAr, n.Quantity, n.WarehouseId,
            n.ReceiverName, n.ReceiverNationalId, n.ReceiverPhone, n.PeriodType?.ToString(), money ? n.Amount : null,
            n.AccountId, n.FundId, n.ExpenseCategoryId, n.Description, n.Priority.ToString(), NeedLabels.Ar(n.Priority), n.NeededBy,
            n.Status.ToString(), NeedLabels.Ar(n.Status), n.StatusDate, n.StatusReason, n.CompletedByDocType, n.CompletedByDocId,
            n.CompletedByDocNumber, n.Notes, n.CreatedAtUtc, Tags(n, missing, classes), missing, Source(n, names));
    }

    /// <summary>NWF N2: «بيانات ناقصة» from the need itself; «متاح / غير متاح» (D6, D7), «قيد الشراء», «بانتظار الإكمال» and
    /// «مرتجع جزئيًا» from one <see cref="INeedSupplyReader.ClassifyAsync"/> call per page. «بانتظار الإكمال» for Finance
    /// documents joins in N3.</summary>
    private static IReadOnlyList<string> Tags(Need n, IReadOnlyList<string> missing, NeedSupplyClasses c)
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

        if (c.AwaitingCompletion.Contains(n.Id))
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
