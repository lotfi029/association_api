using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using ExpenseLine = Beneficiaries.Domain.CaseData.FamilyExpense;
using IncomeLine = Beneficiaries.Domain.CaseData.FamilyIncome;

namespace Beneficiaries.Application.Features;

/// <summary>FC A2 (F8): the family's stored totals, ALWAYS recomputed from the source rows (active people, income and expense
/// lines, needs and their lines) in the caller's transaction, under the family's advisory key (<c>0x424C</c>,
/// <see cref="FamilyLinkLock"/>) taken exclusively - two concurrent writers to one family serialise, so the stored totals
/// always equal a fresh SUM. Pending changes are flushed first (the query reads the database; the H16 ordering lesson).</summary>
internal static class FamilyTotalsService
{
    public static async Task<FamilyTotals?> RecomputeAsync(BeneficiariesDbContext db, Guid familyId, CancellationToken ct, bool incomeLinesRemoved = false)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId)], ct);
        await db.SaveChangesAsync(ct);
        Family? family = await db.Families.FirstOrDefaultAsync(f => f.Id == familyId, ct);
        if (family is null)
        {
            return null;
        }

        // ERD rule 6 (Z fix): Deceased and Left people are excluded - their own income / expense lines and needs stay as
        // history (the web greys them «لا تُحتسب») but never count. Family-level rows (no person) always count.
        // FC-FIX-2 (Part B): every figure in ONE query (scalar subqueries), not six round trips.
        IQueryable<Guid> gone = db.Beneficiaries.Where(b => b.FamilyId == familyId && b.Status != BeneficiaryStatus.Active).Select(b => b.Id);
        IQueryable<IncomeLine> incomes = db.FamilyIncomes.Where(l => l.FamilyId == familyId && (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value)));
        // D28: a completed expense line «لا يُحتسب» - it leaves the monthly expense total.
        IQueryable<ExpenseLine> expenseLines = db.FamilyExpenses.Where(l => l.FamilyId == familyId && l.Status == FamilyExpenseStatus.Open
            && (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value)));
        IQueryable<Need> counted = db.Needs.Where(n => n.FamilyId == familyId && (n.BeneficiaryId == null || !gone.Contains(n.BeneficiaryId.Value)));
        // NWF (Q3): «احتياجات مفتوحة» = the Draft needs; the open finance amount = the sum of the Draft finance needs.
        // A cancelled need is not counted at all; a final one counts in the total.
        IQueryable<Need> open = counted.Where(n => n.Status == NeedStatus.Draft);
        var t = await db.Families.Where(f => f.Id == familyId).Select(f => new
        {
            Members = db.Beneficiaries.Count(b => b.FamilyId == familyId && b.Status == BeneficiaryStatus.Active),
            Income = incomes.Sum(l => (decimal?)l.Amount),
            HasIncome = incomes.Any(),
            Expenses = expenseLines.Sum(l => (decimal?)l.Amount),
            Needs = counted.Count(n => n.Status != NeedStatus.Cancelled),
            Open = open.Count(),
            OpenFinance = open.Where(n => n.Kind == NeedKind.Finance).Sum(n => n.Amount),
        }).FirstAsync(ct);
        family.ApplyTotals(
            t.Members, t.Income ?? 0m, t.Expenses ?? 0m, t.HasIncome || incomeLinesRemoved, t.Needs, t.Open, NonZero(t.OpenFinance));
        await db.SaveChangesAsync(ct);
        return ToDto(family, money: true);
    }

    /// <summary>EF translates a SQL SUM as <c>COALESCE(SUM(x), 0.0)</c>; an empty open-needs sum is stored and returned as
    /// <c>0</c>, as it was when the open needs were summed in memory (the JSON keeps its shape).</summary>
    private static decimal NonZero(decimal? sum) => sum is decimal d && d != 0m ? d : 0m;

    /// <summary>NWF: the open finance amount is money - null (never 0) without Finance.Transactions.View.</summary>
    public static FamilyTotals ToDto(Family f, bool money) => new(
        f.MembersCount, f.TotalIncome, f.TotalExpenses, f.NetIncome, f.IncomePerCapita, f.TotalNeedsCount, f.OpenNeedsCount,
        money ? f.OpenFinanceAmount : null);

    /// <summary>NWF (security review): totals sent back to a caller hide the open finance amount without
    /// Finance.Transactions.View, the same as the family reads.</summary>
    public static FamilyTotals ForCaller(FamilyTotals totals, ICurrentUser currentUser) =>
        Needs.NeedView.CanSeeMoney(currentUser) ? totals : totals with { OpenFinanceAmount = null };
}

/// <summary>FC A2/A3 (lifecycle, ERD rule 15), NWF (06 "Moves and merges"): when people move to another family (move,
/// split or merge), THEIR Draft needs (with the needs' documents), THEIR attachments and THEIR income/expense lines follow
/// them; a final need stays with the family the document finished it for, and the family-level rows stay with the family
/// they were recorded on (on a merge, the inactive source keeps its final needs as history). Tracked updates - audited (no
/// set-based write on an <c>IAuditable</c>). Both families' totals are recomputed. The caller holds both families' keys;
/// the need keys are taken after them (06 lock order). A need with a Draft document waiting (D24) never reaches here - the
/// restructure blocker <c>Family.HasOpenNeedDocuments</c> refuses the move first.</summary>
internal static class CaseDataLifecycle
{
    /// <summary>RVF (merge gap), NWF: the source family's own Draft needs (no person) follow it into the target - a merged
    /// family is history. There is no "one open need per root" rule any more (03), so a need moves whole.</summary>
    public static async Task MergeFamilyNeedsAsync(BeneficiariesDbContext db, Guid fromFamilyId, Guid toFamilyId, CancellationToken ct)
    {
        await MoveDraftNeedsAsync(db, db.Needs.Where(n => n.FamilyId == fromFamilyId && n.BeneficiaryId == null), toFamilyId, ct);
        await db.SaveChangesAsync(ct);
        await DetachSplitSourcesAsync(db, [fromFamilyId, toFamilyId], ct);
    }

    public static async Task FollowPeopleAsync(
        BeneficiariesDbContext db, IReadOnlyCollection<Guid> people, Guid fromFamilyId, Guid toFamilyId, CancellationToken ct)
    {
        if (people.Count > 0)
        {
            await MoveDraftNeedsAsync(db, db.Needs.Where(n => n.FamilyId == fromFamilyId
                && n.BeneficiaryId != null && people.Contains(n.BeneficiaryId.Value)), toFamilyId, ct);
            foreach (Attachment a in await db.Attachments.Where(a => a.FamilyId == fromFamilyId
                && a.BeneficiaryId != null && people.Contains(a.BeneficiaryId.Value)).ToListAsync(ct))
            {
                a.MoveToFamily(toFamilyId);
            }

            foreach (IncomeLine line in await db.FamilyIncomes.Where(l => l.FamilyId == fromFamilyId && l.BeneficiaryId != null && people.Contains(l.BeneficiaryId.Value)).ToListAsync(ct))
            {
                line.MoveToFamily(toFamilyId);
            }

            foreach (ExpenseLine line in await db.FamilyExpenses.Where(l => l.FamilyId == fromFamilyId && l.BeneficiaryId != null && people.Contains(l.BeneficiaryId.Value)).ToListAsync(ct))
            {
                line.MoveToFamily(toFamilyId);
            }
        }

        await db.SaveChangesAsync(ct);
        await DetachSplitSourcesAsync(db, [fromFamilyId, toFamilyId], ct);
        await FamilyTotalsService.RecomputeAsync(db, fromFamilyId, ct);
        await FamilyTotalsService.RecomputeAsync(db, toFamilyId, ct);
    }

    /// <summary>FC-FIX-1 (03 "the expense source"): a need never points at an expense line of another family. After a move,
    /// a final need left behind while its line moved, or a Draft need that moved while its family-level line stayed, drops
    /// its source. Runs on the flushed rows of the two families.</summary>
    private static async Task DetachSplitSourcesAsync(BeneficiariesDbContext db, Guid[] familyIds, CancellationToken ct)
    {
        List<Need> split = await db.Needs
            .Where(n => familyIds.Contains(n.FamilyId) && n.SourceExpenseLineId != null
                && db.FamilyExpenses.Any(l => l.Id == n.SourceExpenseLineId && l.FamilyId != n.FamilyId))
            .ToListAsync(ct);
        foreach (Need need in split)
        {
            need.DetachSourceExpense();
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The Draft needs among <paramref name="candidates"/> and their documents' attachments move to the target,
    /// under the need keys (Inventory and Finance take the same keys before they make a document from a need).</summary>
    private static async Task MoveDraftNeedsAsync(
        BeneficiariesDbContext db, IQueryable<Need> candidates, Guid toFamilyId, CancellationToken ct)
    {
        Guid[] ids = await candidates.Where(n => n.Status == NeedStatus.Draft).Select(n => n.Id).ToArrayAsync(ct);
        if (ids.Length == 0)
        {
            return;
        }

        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(ids), ct);
        List<Need> needs = await db.Needs.Where(n => ids.Contains(n.Id) && n.Status == NeedStatus.Draft).ToListAsync(ct);
        foreach (Need need in needs)
        {
            need.MoveToFamily(toFamilyId).ThrowIfFailed();
        }

        List<Guid> attachmentIds = await db.NeedDocuments.Where(d => ids.Contains(d.NeedId)).Select(d => d.AttachmentId).ToListAsync(ct);
        foreach (Attachment a in await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(ct))
        {
            a.MoveToFamily(toFamilyId);
        }
    }
}

/// <summary>FC A2: the standard address chain - every given id exists; a centre belongs to the governorate and a village to
/// the centre (400); a NEWLY chosen one is active (409; one the family already has may stay). D6: the governorate is
/// required on the canonical create only.</summary>
internal static class FamilyAddress
{
    public static async Task<Result> CheckAsync(
        BeneficiariesDbContext db, Guid? governorateId, Guid? centerId, Guid? villageId, Family? current, CancellationToken ct)
    {
        if (centerId is not null && governorateId is null || villageId is not null && centerId is null)
        {
            return Result.Failure(CaseDataErrors.AddressChainInvalid);
        }

        if (governorateId is Guid g)
        {
            bool? active = await db.Governorates.Where(x => x.Id == g).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (active == false && g != current?.GovernorateId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        if (centerId is Guid c)
        {
            var center = await db.Centers.Where(x => x.Id == c).Select(x => new { x.GovernorateId, x.IsActive }).FirstOrDefaultAsync(ct);
            if (center is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (center.GovernorateId != governorateId)
            {
                return Result.Failure(CaseDataErrors.AddressChainInvalid);
            }

            if (!center.IsActive && c != current?.CenterId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        if (villageId is Guid v)
        {
            var village = await db.Villages.Where(x => x.Id == v).Select(x => new { x.CenterId, x.IsActive }).FirstOrDefaultAsync(ct);
            if (village is null)
            {
                return Result.Failure(CaseDataErrors.AddressNotFound);
            }

            if (village.CenterId != centerId)
            {
                return Result.Failure(CaseDataErrors.AddressChainInvalid);
            }

            if (!village.IsActive && v != current?.VillageId)
            {
                return Result.Failure(CaseDataErrors.AddressInactive);
            }
        }

        return Result.Success();
    }
}

// ─── lookups ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal static class CaseLookupSets
{
    /// <summary>FC-FIX-2 (Part B): the parent and the active filters are applied to the table BEFORE the projection (a Where on
    /// the projected record does not translate - the H17/N9 trap), so a village list reads one centre's villages, never all of
    /// them. <paramref name="parentId"/> applies to centres and villages only.</summary>
    public static IQueryable<CaseLookupItem>? Query(BeneficiariesDbContext db, string kind, Guid? parentId = null, bool includeInactive = true) => kind switch
    {
        CaseLookupKinds.Governorates => db.Governorates.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, x.Code, null)),
        CaseLookupKinds.Centers => db.Centers.Where(x => (includeInactive || x.IsActive) && (parentId == null || x.GovernorateId == parentId))
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, x.GovernorateId, null, null)),
        CaseLookupKinds.Villages => db.Villages.Where(x => (includeInactive || x.IsActive) && (parentId == null || x.CenterId == parentId))
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, x.CenterId, null, null)),
        CaseLookupKinds.IncomeTypes => db.IncomeTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null, null)),
        CaseLookupKinds.ExpenseTypes => db.ExpenseTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null, x.NeedCategoryId)),
        CaseLookupKinds.DocumentTypes => db.DocumentTypes.Where(x => includeInactive || x.IsActive)
            .Select(x => new CaseLookupItem(x.Id, x.NameAr, x.SortOrder, x.IsActive, null, null, null)),
        _ => null,
    };

    public static async Task<CaseLookup?> FindAsync(BeneficiariesDbContext db, string kind, Guid id, CancellationToken ct) => kind switch
    {
        CaseLookupKinds.Governorates => await db.Governorates.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.Centers => await db.Centers.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.Villages => await db.Villages.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.IncomeTypes => await db.IncomeTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.ExpenseTypes => await db.ExpenseTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        CaseLookupKinds.DocumentTypes => await db.DocumentTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
        _ => null,
    };
}

internal sealed class GetCaseLookupsHandler(BeneficiariesDbContext db) : IQueryHandler<GetCaseLookupsQuery, IReadOnlyList<CaseLookupItem>>
{
    public async Task<Result<IReadOnlyList<CaseLookupItem>>> HandleAsync(GetCaseLookupsQuery query, CancellationToken ct = default)
    {
        IQueryable<CaseLookupItem>? rows = CaseLookupSets.Query(db, query.Kind, query.ParentId, query.IncludeInactive);
        if (rows is null)
        {
            return Result.Failure<IReadOnlyList<CaseLookupItem>>(CaseDataErrors.LookupKindUnknown);
        }

        // Filtered in SQL; ordered in memory (ordinal name order, the same on every database collation).
        List<CaseLookupItem> list = await rows.ToListAsync(ct);
        return list.OrderBy(r => r.SortOrder).ThenBy(r => r.NameAr, StringComparer.Ordinal).ThenBy(r => r.Id).ToList();
    }
}

internal sealed class SearchAddressPlacesHandler(BeneficiariesDbContext db) : IQueryHandler<SearchAddressPlacesQuery, IReadOnlyList<AddressPlace>>
{
    private const int Limit = 20;

    public async Task<Result<IReadOnlyList<AddressPlace>>> HandleAsync(SearchAddressPlacesQuery query, CancellationToken ct = default)
    {
        string? like = LikePattern.Contains(query.Search);
        if (like is null)
        {
            return Array.Empty<AddressPlace>();
        }

        string starts = like[1..];
        List<AddressPlace> places = await (
            from v in db.Villages
            join c in db.Centers on v.CenterId equals c.Id
            join g in db.Governorates on c.GovernorateId equals g.Id
            where v.IsActive && c.IsActive && g.IsActive && EF.Functions.ILike(v.NameAr, like, LikePattern.EscapeChar)
            orderby EF.Functions.ILike(v.NameAr, starts, LikePattern.EscapeChar) descending, v.NameAr, c.NameAr, v.Id
            select new AddressPlace(g.Id, g.NameAr, c.Id, c.NameAr, v.Id, v.NameAr)).Take(Limit).ToListAsync(ct);
        if (places.Count < Limit)
        {
            places.AddRange(await (
                from c in db.Centers
                join g in db.Governorates on c.GovernorateId equals g.Id
                where c.IsActive && g.IsActive && EF.Functions.ILike(c.NameAr, like, LikePattern.EscapeChar)
                orderby EF.Functions.ILike(c.NameAr, starts, LikePattern.EscapeChar) descending, c.NameAr, g.NameAr, c.Id
                select new AddressPlace(g.Id, g.NameAr, c.Id, c.NameAr, null, null)).Take(Limit - places.Count).ToListAsync(ct));
        }

        if (places.Count < Limit)
        {
            places.AddRange(await db.Governorates
                .Where(g => g.IsActive && EF.Functions.ILike(g.NameAr, like, LikePattern.EscapeChar))
                .OrderByDescending(g => EF.Functions.ILike(g.NameAr, starts, LikePattern.EscapeChar)).ThenBy(g => g.NameAr)
                .Select(g => new AddressPlace(g.Id, g.NameAr, null, null, null, null)).Take(Limit - places.Count).ToListAsync(ct));
        }

        return places;
    }
}

internal sealed class CaseLookupValidator : AbstractValidator<CreateCaseLookupCommand>
{
    public CaseLookupValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(CaseLookup.NameMax);
        RuleFor(c => c.Code).Matches("^[0-9]{2}$").When(c => !string.IsNullOrWhiteSpace(c.Code)).WithMessage("كود المحافظة رقمان.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10000).When(c => c.SortOrder is not null);
    }
}

internal sealed class UpdateCaseLookupValidator : AbstractValidator<UpdateCaseLookupCommand>
{
    public UpdateCaseLookupValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(CaseLookup.NameMax);
        RuleFor(c => c.Code).Matches("^[0-9]{2}$").When(c => !string.IsNullOrWhiteSpace(c.Code)).WithMessage("كود المحافظة رقمان.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10000).When(c => c.SortOrder is not null);
    }
}

/// <summary>Settings.Update (the lookup permission). A centre needs its governorate, a village its centre; names are unique
/// per list (per parent for centres and villages) - checked first (409), the unique index is the backstop.</summary>
internal sealed class CreateCaseLookupHandler(BeneficiariesDbContext db) : ICommandHandler<CreateCaseLookupCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCaseLookupCommand command, CancellationToken ct = default)
    {
        if (CaseLookupSets.Query(db, command.Kind) is null)
        {
            return Result.Failure<Guid>(CaseDataErrors.LookupKindUnknown);
        }

        string name = command.NameAr.Trim();
        int sort = command.SortOrder ?? 0;
        Result<CaseLookup> row;
        switch (command.Kind)
        {
            case CaseLookupKinds.Centers:
                if (command.ParentId is not Guid gov)
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentRequired);
                }

                if (!await db.Governorates.AnyAsync(g => g.Id == gov, ct))
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentNotFound);
                }

                row = Lift(Center.Create(gov, name, sort));
                break;
            case CaseLookupKinds.Villages:
                if (command.ParentId is not Guid center)
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentRequired);
                }

                if (!await db.Centers.AnyAsync(c => c.Id == center, ct))
                {
                    return Result.Failure<Guid>(CaseDataErrors.LookupParentNotFound);
                }

                row = Lift(Village.Create(center, name, sort));
                break;
            case CaseLookupKinds.Governorates:
                row = Lift(Governorate.Create(name, sort, command.Code));
                break;
            case CaseLookupKinds.IncomeTypes:
                row = Lift(IncomeType.Create(name, sort));
                break;
            case CaseLookupKinds.ExpenseTypes:
                row = Lift(ExpenseType.Create(name, sort));
                break;
            default:
                row = Lift(DocumentType.Create(name, sort));
                break;
        }

        Guid? parent = command.Kind is CaseLookupKinds.Centers or CaseLookupKinds.Villages ? command.ParentId : null;
        if ((await CaseLookupSets.Query(db, command.Kind, parent)!.ToListAsync(ct)).Any(r => r.NameAr == name && r.ParentId == parent))
        {
            return Result.Failure<Guid>(CaseDataErrors.LookupNameTaken);
        }

        if (row.IsFailure)
        {
            return row.Error;
        }

        if (row.Value is ExpenseType type)
        {
            Result suggested = await ExpenseTypeCategory.SetAsync(db, type, command.NeedCategoryId, ct);
            if (suggested.IsFailure)
            {
                return Result.Failure<Guid>(suggested.Error);
            }
        }

        db.Add(row.Value!);
        await db.SaveChangesAsync(ct);
        return row.Value!.Id;
    }

    private static Result<CaseLookup> Lift<T>(Result<T> created)
        where T : CaseLookup => created.IsFailure ? created.Error : created.Value!;
}

/// <summary>An expense type suggests a selectable, active need category. The one it already holds stays accepted, so a
/// rename is not refused because the category was deactivated since.</summary>
internal static class ExpenseTypeCategory
{
    public static async Task<Result> SetAsync(BeneficiariesDbContext db, ExpenseType type, Guid? categoryId, CancellationToken ct)
    {
        if (categoryId is Guid id && id != type.NeedCategoryId)
        {
            var category = await db.NeedCategories.AsNoTracking().Where(c => c.Id == id)
                .Select(c => new { c.IsSelectable, c.IsActive }).FirstOrDefaultAsync(ct);
            if (category is null)
            {
                return Result.Failure(CaseDataErrors.CategoryNotFound);
            }

            if (!category.IsSelectable)
            {
                return Result.Failure(CaseDataErrors.NeedCategoryNotSelectable);
            }

            if (!category.IsActive)
            {
                return Result.Failure(CaseDataErrors.NeedCategoryInactive);
            }
        }

        type.SuggestCategory(categoryId);
        return Result.Success();
    }
}

internal sealed class UpdateCaseLookupHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateCaseLookupCommand>
{
    public async Task<Result> HandleAsync(UpdateCaseLookupCommand command, CancellationToken ct = default)
    {
        if (CaseLookupSets.Query(db, command.Kind) is null)
        {
            return Result.Failure(CaseDataErrors.LookupKindUnknown);
        }

        CaseLookup? row = await CaseLookupSets.FindAsync(db, command.Kind, command.Id, ct);
        if (row is null)
        {
            return Result.Failure(CaseDataErrors.LookupNotFound);
        }

        string name = command.NameAr.Trim();
        Guid? parent = row switch { Center c => c.GovernorateId, Village v => v.CenterId, _ => null };
        if ((await CaseLookupSets.Query(db, command.Kind, parent)!.ToListAsync(ct)).Any(r => r.NameAr == name && r.ParentId == parent && r.Id != command.Id))
        {
            return Result.Failure(CaseDataErrors.LookupNameTaken);
        }

        Result updated = row.Update(name, command.SortOrder ?? row.SortOrder);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (row is Governorate g)
        {
            g.SetCode(command.Code);
        }

        if (row is ExpenseType type)
        {
            Result suggested = await ExpenseTypeCategory.SetAsync(db, type, command.NeedCategoryId, ct);
            if (suggested.IsFailure)
            {
                return suggested;
            }
        }

        row.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ─── housing and research ────────────────────────────────────────────────────────────────────────────────────────────────

internal static class CaseEnums
{
    public static string? Name<T>(T? v)
        where T : struct, Enum => v?.ToString();

    public static string? Ar<T>(T? v)
        where T : struct, Enum => v is null ? null : CaseDataLabels.Ar(v.Value);

    /// <summary>A null/blank value is "not set"; anything else must be a defined name.</summary>
    public static bool TryParse<T>(string? s, out T? value)
        where T : struct, Enum
    {
        value = null;
        if (string.IsNullOrWhiteSpace(s))
        {
            return true;
        }

        if (EnumInput.TryParseDefined(s, out T parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }
}

internal sealed class GetFamilyHousingHandler(BeneficiariesDbContext db) : IQueryHandler<GetFamilyHousingQuery, HousingDto>
{
    public async Task<Result<HousingDto>> HandleAsync(GetFamilyHousingQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<HousingDto>(FamilyErrors.NotFound);
        }

        FamilyHousing? h = await db.FamilyHousing.AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.FamilyId, ct);
        return HousingRead.From(h);
    }
}

internal static class HousingRead
{
    public static HousingDto From(FamilyHousing? h) => h is null
        ? new HousingDto(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)
        : new HousingDto(
            CaseEnums.Name(h.DwellingType), CaseEnums.Ar(h.DwellingType), CaseEnums.Name(h.Tenure), CaseEnums.Ar(h.Tenure),
            h.FloorsCount, h.RoomsCount, CaseEnums.Name(h.Bathroom), CaseEnums.Ar(h.Bathroom), CaseEnums.Name(h.Roof), CaseEnums.Ar(h.Roof),
            CaseEnums.Name(h.Walls), CaseEnums.Ar(h.Walls), CaseEnums.Name(h.Flooring), CaseEnums.Ar(h.Flooring),
            CaseEnums.Name(h.Paint), CaseEnums.Ar(h.Paint), CaseEnums.Name(h.OverallCondition), CaseEnums.Ar(h.OverallCondition), h.Notes);

    public static ResearchDto From(FamilyResearch? r) => r is null
        ? new ResearchDto(null, null, null, null, false, false, null, null, null, null)
        : new ResearchDto(
            r.ResearcherName, r.ResearchDate, CaseEnums.Name(r.ResearcherOpinion), CaseEnums.Ar(r.ResearcherOpinion), r.AidInKind,
            r.AidCash, r.ResearcherNotes, r.ReviewerName, r.ReviewDate, r.ReviewerNotes);
}

internal sealed class UpdateFamilyHousingValidator : AbstractValidator<UpdateFamilyHousingCommand>
{
    public UpdateFamilyHousingValidator()
    {
        RuleFor(c => c.Housing).NotNull();
        RuleFor(c => c.Housing.FloorsCount).InclusiveBetween((short)0, (short)50).When(c => c.Housing?.FloorsCount is not null).WithMessage("عدد الأدوار من 0 إلى 50.");
        RuleFor(c => c.Housing.RoomsCount).InclusiveBetween((short)0, (short)50).When(c => c.Housing?.RoomsCount is not null).WithMessage("عدد الغرف من 0 إلى 50.");
        RuleFor(c => c.Housing.Notes).MaximumLength(FamilyHousing.NotesMax).When(c => c.Housing is not null);
    }
}

internal sealed class UpdateFamilyHousingHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateFamilyHousingCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyHousingCommand command, CancellationToken ct = default)
    {
        // RVF: the family key first - two first saves can't both insert the 1:1 row (a 23505 became a generic 409).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        HousingRequest r = command.Housing;
        if (!CaseEnums.TryParse(r.DwellingType, out DwellingType? dwelling) || !CaseEnums.TryParse(r.Tenure, out HousingTenure? tenure)
            || !CaseEnums.TryParse(r.Bathroom, out BathroomKind? bathroom) || !CaseEnums.TryParse(r.Roof, out RoofKind? roof)
            || !CaseEnums.TryParse(r.Walls, out WallsKind? walls) || !CaseEnums.TryParse(r.Flooring, out FlooringKind? flooring)
            || !CaseEnums.TryParse(r.Paint, out PaintKind? paint) || !CaseEnums.TryParse(r.OverallCondition, out HousingCondition? condition))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        FamilyHousing? h = await db.FamilyHousing.FirstOrDefaultAsync(x => x.Id == command.FamilyId, ct);
        if (h is null)
        {
            h = FamilyHousing.For(command.FamilyId);
            db.FamilyHousing.Add(h);
        }

        h.Update(dwelling, tenure, r.FloorsCount, r.RoomsCount, bathroom, roof, walls, flooring, paint, condition, r.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetFamilyResearchHandler(BeneficiariesDbContext db) : IQueryHandler<GetFamilyResearchQuery, ResearchDto>
{
    public async Task<Result<ResearchDto>> HandleAsync(GetFamilyResearchQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<ResearchDto>(FamilyErrors.NotFound);
        }

        return HousingRead.From(await db.FamilyResearch.AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.FamilyId, ct));
    }
}

internal sealed class UpdateFamilyResearchValidator : AbstractValidator<UpdateFamilyResearchCommand>
{
    public UpdateFamilyResearchValidator()
    {
        RuleFor(c => c.Research).NotNull();
        RuleFor(c => c.Research.ResearcherName).MaximumLength(FamilyResearch.NameMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ReviewerName).MaximumLength(FamilyResearch.NameMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ResearcherNotes).MaximumLength(FamilyResearch.NotesMax).When(c => c.Research is not null);
        RuleFor(c => c.Research.ReviewerNotes).MaximumLength(FamilyResearch.NotesMax).When(c => c.Research is not null);
    }
}

internal sealed class UpdateFamilyResearchHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateFamilyResearchCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyResearchCommand command, CancellationToken ct = default)
    {
        // RVF: the family key first - two first saves can't both insert the 1:1 row (a 23505 became a generic 409).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        ResearchRequest r = command.Research;
        if (!CaseEnums.TryParse(r.ResearcherOpinion, out ResearcherOpinion? opinion))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        FamilyResearch? row = await db.FamilyResearch.FirstOrDefaultAsync(x => x.Id == command.FamilyId, ct);
        if (row is null)
        {
            row = FamilyResearch.For(command.FamilyId);
            db.FamilyResearch.Add(row);
        }

        row.Update(r.ResearcherName, r.ResearchDate, opinion, r.AidInKind, r.AidCash, r.ResearcherNotes, r.ReviewerName, r.ReviewDate, r.ReviewerNotes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
