using Beneficiaries.Application.Features.Needs;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.FamilyMoney;

/// <summary>Inventory.Beneficiaries.View. <c>GET /api/families/{id}/incomes|expenses</c>: the family's lines and their total
/// (expenses: the Open lines only, D28).</summary>
internal sealed class GetFamilyMoneyHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetFamilyMoneyQuery, FamilyMoneyDto>
{
    public async Task<Result<FamilyMoneyDto>> HandleAsync(GetFamilyMoneyQuery query, CancellationToken ct = default)
    {
        if (!MoneyKinds.TryParse(query.Kind, out bool incomes))
        {
            return Result.Failure<FamilyMoneyDto>(CaseDataErrors.MoneyKindUnknown);
        }

        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<FamilyMoneyDto>(FamilyErrors.NotFound);
        }

        var viewer = new MoneyViewer(currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser));
        List<MoneyLineDto> lines = await FamilyMoneyReader.ReadAsync(db, query.FamilyId, incomes, viewer, ct);
        return new FamilyMoneyDto(lines, FamilyMoneyReader.Total(lines));
    }
}

/// <summary>The two lists of the money tab, by their route names.</summary>
internal static class MoneyKinds
{
    public const string Incomes = "incomes";
    public const string Expenses = "expenses";

    public static bool TryParse(string kind, out bool incomes)
    {
        incomes = kind == Incomes;
        return incomes || kind == Expenses;
    }
}

/// <summary>Who reads the lines: <see cref="Health"/> = Members.Health (F4), <see cref="Money"/> = Finance.Transactions.View
/// (a finance need's amount under a line).</summary>
internal sealed record MoneyViewer(bool Health, bool Money);

/// <summary>FC A2 / NWF: a family's income or expense lines as the tab, the dossier and the case-study form read them, in a
/// fixed number of queries. A line that was tied to a medical need before NWF (<see cref="SensitiveNeeds.LegacyIds"/>) shows
/// its type and amount only without Members.Health.</summary>
internal static class FamilyMoneyReader
{
    private sealed record Raw(Guid Id, Guid? BeneficiaryId, Guid TypeId, decimal Amount, string? Note, FamilyExpenseStatus? Status, DateOnly? StatusDate);

    public static async Task<List<MoneyLineDto>> ReadAsync(
        BeneficiariesDbContext db, Guid familyId, bool incomes, MoneyViewer viewer, CancellationToken ct)
    {
        List<Raw> raw = incomes
            ? await db.FamilyIncomes.AsNoTracking().Where(l => l.FamilyId == familyId)
                .Select(l => new Raw(l.Id, l.BeneficiaryId, l.IncomeTypeId, l.Amount, l.Note, null, null)).ToListAsync(ct)
            : await db.FamilyExpenses.AsNoTracking().Where(l => l.FamilyId == familyId)
                .Select(l => new Raw(l.Id, l.BeneficiaryId, l.ExpenseTypeId, l.Amount, l.Note, l.Status, l.StatusDate)).ToListAsync(ct);
        Dictionary<Guid, string> types = await TypeNamesAsync(db, incomes, [.. raw.Select(r => r.TypeId).Distinct()], ct);
        Guid[] personIds = [.. raw.Select(r => r.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> people = await db.Beneficiaries.AsNoTracking().Where(b => personIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        Guid[] lineIds = [.. raw.Select(r => r.Id)];
        HashSet<Guid> legacy = viewer.Health ? [] : [.. await SensitiveNeeds.LegacyIds(db).Where(id => lineIds.Contains(id)).ToListAsync(ct)];
        ILookup<Guid, ExpenseLineNeedDto> needs = incomes ? Enumerable.Empty<ExpenseLineNeedDto>().ToLookup(_ => Guid.Empty)
            : await LineNeedsAsync(db, lineIds, viewer, ct);
        return [.. raw
            .Select(r => Dto(r, types, people, legacy.Contains(r.Id), incomes ? null : needs[r.Id].ToList()))
            .OrderBy(l => l.TypeAr).ThenBy(l => l.BeneficiaryNameAr).ThenBy(l => l.Id)];
    }

    /// <summary>D28: a completed expense line «لا يُحتسب».</summary>
    public static decimal Total(IEnumerable<MoneyLineDto> lines) =>
        lines.Where(l => l.Status != ExpenseLineStatusNames.Completed).Sum(l => l.Amount);

    /// <summary>D28: the expense line's status in Arabic (the dossier); an income line has none.</summary>
    public static string StatusAr(string? status) => status switch
    {
        ExpenseLineStatusNames.Open => "قائم",
        ExpenseLineStatusNames.Completed => "مكتمل (لا يُحتسب)",
        _ => "",
    };

    private static MoneyLineDto Dto(
        Raw r, Dictionary<Guid, string> types, Dictionary<Guid, string> people, bool restricted, List<ExpenseLineNeedDto>? needs) => new(
        r.Id, r.BeneficiaryId, r.BeneficiaryId is Guid p && people.TryGetValue(p, out string? pn) ? pn : null,
        r.TypeId, types.GetValueOrDefault(r.TypeId, "—"), r.Amount, restricted ? null : r.Note, restricted,
        r.Status?.ToString(), r.StatusDate, needs);

    private static async Task<Dictionary<Guid, string>> TypeNamesAsync(BeneficiariesDbContext db, bool incomes, Guid[] typeIds, CancellationToken ct) =>
        incomes
            ? await db.IncomeTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.NameAr, ct)
            : await db.ExpenseTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.NameAr, ct);

    /// <summary>D27: the needs made from each line, newest first - one query. A health-hidden need is <c>{ hidden: true }</c>;
    /// a finance amount is null without Finance.Transactions.View (never 0).</summary>
    private static async Task<ILookup<Guid, ExpenseLineNeedDto>> LineNeedsAsync(
        BeneficiariesDbContext db, Guid[] lineIds, MoneyViewer viewer, CancellationToken ct)
    {
        IQueryable<Guid> sensitive = SensitiveNeeds.CategoryIds(db);
        var rows = await db.Needs.AsNoTracking()
            .Where(n => n.SourceExpenseLineId != null && lineIds.Contains(n.SourceExpenseLineId.Value))
            .OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id)
            .Select(n => new { Line = n.SourceExpenseLineId ?? Guid.Empty, n.Id, n.Number, n.Kind, n.Status, n.Amount, Hidden = sensitive.Contains(n.CategoryId) })
            .ToListAsync(ct);
        return rows.ToLookup(
            r => r.Line,
            r => !viewer.Health && r.Hidden
                ? ExpenseLineNeedDto.HiddenNeed
                : new ExpenseLineNeedDto(r.Id, r.Number, r.Kind.ToString(), r.Status.ToString(), viewer.Money ? r.Amount : null, false));
    }
}
