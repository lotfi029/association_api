using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>FC A3 (ERD v4 H1-H6): the tree, read once per request (small, ~100 nodes), with the rules from a node's root.</summary>
internal sealed class NeedTreeIndex
{
    private NeedTreeIndex(List<NeedCategory> all)
    {
        All = all;
        ById = all.ToDictionary(c => c.Id);
    }

    public List<NeedCategory> All { get; }
    public Dictionary<Guid, NeedCategory> ById { get; }

    public static async Task<NeedTreeIndex> LoadAsync(BeneficiariesDbContext db, CancellationToken ct) =>
        new(await db.NeedCategories.AsNoTracking().ToListAsync(ct));

    public NeedCategory Root(NeedCategory node) => NeedTree.RootOf(ById, node);

    public bool IsUnder(NeedCategory node, Guid rootId) => Root(node).Id == rootId;

    public string Path(Guid id)
    {
        var names = new List<string>();
        for (Guid? cur = id; cur is Guid c && ById.TryGetValue(c, out NeedCategory? n); cur = n.ParentId)
        {
            names.Insert(0, n.NameAr);
        }

        return string.Join(" › ", names);
    }

    public string Name(Guid id) => ById.TryGetValue(id, out NeedCategory? n) ? n.NameAr : "—";

    public static IReadOnlyList<Guid> StatusIds(NeedCategory c) =>
        string.IsNullOrWhiteSpace(c.SocialStatusFilter) ? [] : JsonSerializer.Deserialize<List<Guid>>(c.SocialStatusFilter) ?? [];
}

internal static class NeedEnums
{
    public static bool TryParse<T>(string? s, T fallback, out T value)
        where T : struct, Enum
    {
        value = fallback;
        if (string.IsNullOrWhiteSpace(s))
        {
            return true;
        }

        return EnumInput.TryParseDefined(s, out value);
    }
}

// ─── the tree ────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The tree (Settings: <c>Settings.View</c>; picker: <c>Inventory.Beneficiaries.View</c>). A sensitive root and its
/// branch are absent without <c>Members.Health</c> (F4 - medical roots are health data, even in Settings).</summary>
internal sealed class GetNeedTreeHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetNeedTreeQuery, IReadOnlyList<NeedCategoryNode>>
{
    public async Task<Result<IReadOnlyList<NeedCategoryNode>>> HandleAsync(GetNeedTreeQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        List<NeedCategory> visible = [.. tree.All.Where(c => (query.IncludeInactive || c.IsActive) && (health || !tree.Root(c).IsSensitive))];
        ILookup<Guid?, NeedCategory> children = visible.ToLookup(c => c.ParentId);
        NeedCategoryNode Map(NeedCategory c) => new(
            c.Id, c.ParentId, c.NameAr, c.Level, c.Target?.ToString(), c.Target is NeedTarget t ? NeedLabels.Ar(t) : null, c.IsSensitive, c.MinAge,
            NeedTreeIndex.StatusIds(c), c.IsSelectable, c.DefaultUnit, c.DefaultUnitCost, c.SortOrder, c.IsActive,
            [.. children[c.Id].OrderBy(x => x.SortOrder).ThenBy(x => x.NameAr, StringComparer.Ordinal).Select(Map)]);
        return Result.Success<IReadOnlyList<NeedCategoryNode>>(
            [.. children[null].OrderBy(x => x.SortOrder).ThenBy(x => x.NameAr, StringComparer.Ordinal).Select(Map)]);
    }
}

internal sealed class NeedCategoryRequestValidator : AbstractValidator<NeedCategoryRequest>
{
    public NeedCategoryRequestValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم التصنيف مطلوب.").MaximumLength(NeedCategory.NameMax);
        RuleFor(c => c.MinAge).InclusiveBetween(0, 120).When(c => c.MinAge is not null).WithMessage("السن الأدنى من 0 إلى 120.");
        RuleFor(c => c.DefaultUnit).MaximumLength(NeedCategory.UnitMax);
        RuleFor(c => c.DefaultUnitCost).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true).When(c => c.DefaultUnitCost is not null)
            .WithMessage("التكلفة الافتراضية رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.SortOrder).InclusiveBetween(0, 10000).When(c => c.SortOrder is not null);
        RuleFor(c => c.SocialStatusIds).Must(s => s is null || s.Count <= 20);
    }
}

internal sealed class CreateNeedCategoryValidator : AbstractValidator<CreateNeedCategoryCommand>
{
    public CreateNeedCategoryValidator() => RuleFor(c => c.Category).NotNull().SetValidator(new NeedCategoryRequestValidator());
}

internal sealed class UpdateNeedCategoryValidator : AbstractValidator<UpdateNeedCategoryCommand>
{
    public UpdateNeedCategoryValidator() => RuleFor(c => c.Category).NotNull().SetValidator(new NeedCategoryRequestValidator());
}

internal static class NeedCategoryRules
{
    /// <summary>The root-only fields: required target on a root, nothing on a child (400). A sensitive branch needs Health
    /// (403). Names unique among siblings (409).</summary>
    public static async Task<Result<(NeedTarget? Target, string? Statuses)>> CheckAsync(
        BeneficiariesDbContext db, NeedTreeIndex tree, NeedCategoryRequest r, NeedCategory? parent, Guid? selfId, bool health, CancellationToken ct)
    {
        if (parent is null)
        {
            if (!EnumInput.TryParseDefined(r.Target, out NeedTarget target))
            {
                return Result.Failure<(NeedTarget?, string?)>(CaseDataErrors.CategoryTargetRequired);
            }

            if (r.IsSensitive && !health)
            {
                return Result.Failure<(NeedTarget?, string?)>(CaseDataErrors.NeedHealthRequired);
            }

            Guid[] statuses = [.. (r.SocialStatusIds ?? []).Distinct()];
            if (statuses.Length > 0 && await db.SocialStatuses.CountAsync(s => statuses.Contains(s.Id), ct) != statuses.Length)
            {
                return Result.Failure<(NeedTarget?, string?)>(FamilyErrors.SocialStatusNotFound);
            }

            if (tree.All.Any(c => c.ParentId == null && c.Id != selfId && c.NameAr == r.NameAr.Trim()))
            {
                return Result.Failure<(NeedTarget?, string?)>(CaseDataErrors.CategoryNameTaken);
            }

            return Result.Success<(NeedTarget?, string?)>((target, statuses.Length == 0 ? null : JsonSerializer.Serialize(statuses)));
        }

        if (!string.IsNullOrWhiteSpace(r.Target) || r.IsSensitive || r.MinAge is not null || r.SocialStatusIds is { Count: > 0 })
        {
            return Result.Failure<(NeedTarget?, string?)>(CaseDataErrors.CategoryRootRulesOnly);
        }

        if (tree.All.Any(c => c.ParentId == parent.Id && c.Id != selfId && c.NameAr == r.NameAr.Trim()))
        {
            return Result.Failure<(NeedTarget?, string?)>(CaseDataErrors.CategoryNameTaken);
        }

        return Result.Success<(NeedTarget?, string?)>((null, null));
    }
}

/// <summary>Settings.Update. A root (no parent) or a child under a level-1/2 node (≤ 3 levels, H1).</summary>
internal sealed class CreateNeedCategoryHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<CreateNeedCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateNeedCategoryCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        NeedCategoryRequest r = command.Category;
        NeedCategory? parent = null;
        if (r.ParentId is Guid pid)
        {
            if (!tree.ById.TryGetValue(pid, out parent) || !health && tree.Root(parent).IsSensitive)
            {
                return Result.Failure<Guid>(CaseDataErrors.CategoryNotFound);
            }

            if (parent.Level >= NeedCategory.MaxLevel)
            {
                return Result.Failure<Guid>(CaseDataErrors.CategoryTooDeep);
            }
        }

        Result<(NeedTarget? Target, string? Statuses)> rules = await NeedCategoryRules.CheckAsync(db, tree, r, parent, null, health, ct);
        if (rules.IsFailure)
        {
            return Result.Failure<Guid>(rules.Error);
        }

        Result<NeedCategory> category = (parent is null
            ? NeedCategory.CreateRoot(r.NameAr, rules.Value.Target!.Value, r.IsSensitive, (short?)r.MinAge, rules.Value.Statuses, r.IsSelectable, r.DefaultUnit, r.DefaultUnitCost, r.SortOrder ?? 0)
            : NeedCategory.CreateChild(parent, r.NameAr, r.IsSelectable, r.DefaultUnit, r.DefaultUnitCost, r.SortOrder ?? 0)).AddTo(db.NeedCategories);
        if (category.IsFailure)
        {
            return category.Error;
        }

        await db.SaveChangesAsync(ct);
        return category.Value!.Id;
    }
}

/// <summary>Settings.Update. The parent never changes (no move across roots once used, schema §8).</summary>
internal sealed class UpdateNeedCategoryHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedCategoryCommand>
{
    private static bool SameStatuses(string? a, string? b)
    {
        static HashSet<Guid> Parse(string? json) => string.IsNullOrWhiteSpace(json) ? [] : [.. JsonSerializer.Deserialize<Guid[]>(json) ?? []];
        return Parse(a).SetEquals(Parse(b));
    }

    public async Task<Result> HandleAsync(UpdateNeedCategoryCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        NeedCategory? category = await db.NeedCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null || !health && tree.Root(tree.ById[category.Id]).IsSensitive)
        {
            return Result.Failure(CaseDataErrors.CategoryNotFound);
        }

        NeedCategoryRequest r = command.Category with { ParentId = category.ParentId };
        NeedCategory? parent = category.ParentId is Guid pid ? tree.ById[pid] : null;
        Result<(NeedTarget? Target, string? Statuses)> rules = await NeedCategoryRules.CheckAsync(db, tree, r, parent, category.Id, health, ct);
        if (rules.IsFailure)
        {
            return rules;
        }

        if (parent is null && await db.Needs.AnyAsync(n => n.CategoryId == category.Id, ct)
            && (rules.Value.Target != category.Target || r.IsSensitive != category.IsSensitive || (short?)r.MinAge != category.MinAge
                || !SameStatuses(rules.Value.Statuses, category.SocialStatusFilter)))
        {
            // FC-FIX-2 (ERD rule 7): a used root keeps its rules - existing needs must not disagree with them.
            return Result.Failure(CaseDataErrors.CategoryRulesLocked);
        }

        if (parent is null)
        {
            Result updated4 = category.UpdateRoot(r.NameAr, rules.Value.Target!.Value, r.IsSensitive, (short?)r.MinAge, rules.Value.Statuses, r.IsSelectable, r.DefaultUnit, r.DefaultUnitCost, r.SortOrder ?? category.SortOrder);
            if (updated4.IsFailure)
            {
                return updated4.Error;
            }

        }
        else
        {
            Result updated3 = category.UpdateNode(r.NameAr, r.IsSelectable, r.DefaultUnit, r.DefaultUnitCost, r.SortOrder ?? category.SortOrder);
            if (updated3.IsFailure)
            {
                return updated3.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetNeedCategoryActiveHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<SetNeedCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetNeedCategoryActiveCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        NeedCategory? category = await db.NeedCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null || !health && tree.Root(tree.ById[category.Id]).IsSensitive)
        {
            return Result.Failure(CaseDataErrors.CategoryNotFound);
        }

        category.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ─── needs: reads ────────────────────────────────────────────────────────────────────────────────────────────────────────

internal static class NeedRead
{
    private static readonly NeedLineStatus[] Order = [NeedLineStatus.Open, NeedLineStatus.Waiting, NeedLineStatus.InProgress, NeedLineStatus.Fulfilled, NeedLineStatus.Cancelled];

    /// <summary>The needs of the given query, health-filtered, with lines (open first, cancelled last - D6) and documents.
    /// A fixed number of commands whatever the count.</summary>
    public static async Task<List<NeedDto>> ReadAsync(BeneficiariesDbContext db, IQueryable<Need> needs, bool health, CancellationToken ct)
    {
        if (!health)
        {
            needs = needs.Where(n => !SensitiveNeeds.NeedIds(db).Contains(n.Id));
        }

        List<Need> rows = await needs.AsNoTracking().ToListAsync(ct);
        Guid[] ids = [.. rows.Select(n => n.Id)];
        List<NeedLine> lines = ids.Length == 0 ? [] : await db.NeedLines.AsNoTracking().Where(l => ids.Contains(l.NeedId)).ToListAsync(ct);
        var docs = ids.Length == 0 ? [] : await (
            from d in db.NeedDocuments
            join a in db.Attachments on d.AttachmentId equals a.Id
            join t in db.DocumentTypes on d.DocumentTypeId equals t.Id
            where ids.Contains(d.NeedId)
            select new { d, a.Title, a.OriginalName, a.ContentType, a.SizeBytes, a.IsImage, TypeAr = t.NameAr }).ToListAsync(ct);
        Guid[] people = [.. rows.Select(n => n.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = await db.Beneficiaries.Where(b => people.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        ILookup<Guid, NeedLine> byNeed = lines.ToLookup(l => l.NeedId);
        return [.. rows
            .OrderBy(n => Array.IndexOf(Order, n.Status)).ThenBy(n => n.Priority).ThenByDescending(n => n.RequestedOn).ThenBy(n => n.NeedNumber)
            .Select(n => new NeedDto(
                n.Id, n.NeedNumber, n.FamilyId, n.BeneficiaryId, n.BeneficiaryId is Guid b && names.TryGetValue(b, out string? bn) ? bn : null,
                n.CategoryId, tree.Name(n.CategoryId), tree.ById.TryGetValue(n.CategoryId, out NeedCategory? root) && root.IsSensitive,
                n.Status.ToString(), NeedLabels.Ar(n.Status), n.Priority.ToString(), NeedLabels.Ar(n.Priority), n.RequestedOn,
                n.OneTimeCost, n.MonthlyCost, n.LinesCount, n.OpenLinesCount, n.Notes,
                [.. byNeed[n.Id].OrderBy(l => Array.IndexOf(Order, l.Status)).ThenBy(l => l.Priority).ThenBy(l => l.CreatedAtUtc).Select(l => Line(l, tree))],
                [.. docs.Where(x => x.d.NeedId == n.Id).OrderByDescending(x => x.d.CreatedAtUtc).Select(x => new NeedDocumentDto(
                    x.d.Id, x.d.NeedLineId, x.d.AttachmentId, x.Title, x.OriginalName, x.ContentType, x.SizeBytes, x.IsImage,
                    x.d.DocumentTypeId, x.TypeAr, x.d.DocumentDate, x.d.Note))]))];
    }

    public static NeedLineDto Line(NeedLine l, NeedTreeIndex tree) => new(
        l.Id, l.CategoryId, tree.Name(l.CategoryId), tree.Path(l.CategoryId), l.Description, l.Quantity, l.Unit, l.UnitCost, l.TotalCost,
        l.Frequency.ToString(), NeedLabels.Ar(l.Frequency), l.StartDate, l.NeededBy, l.ProviderOrPlace, l.Priority.ToString(),
        NeedLabels.Ar(l.Priority), l.Status.ToString(), NeedLabels.Ar(l.Status), l.StatusDate, l.StatusNote, l.Notes);
}

internal sealed class GetFamilyNeedsHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetFamilyNeedsQuery, IReadOnlyList<NeedDto>>
{
    public async Task<Result<IReadOnlyList<NeedDto>>> HandleAsync(GetFamilyNeedsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<NeedDto>>(FamilyErrors.NotFound);
        }

        IQueryable<Need> needs = db.Needs.Where(n => n.FamilyId == query.FamilyId);
        if (query.RootId is Guid root)
        {
            needs = needs.Where(n => n.CategoryId == root);
        }

        if (query.BeneficiaryId is Guid person)
        {
            needs = needs.Where(n => n.BeneficiaryId == person);
        }

        if (EnumInput.TryParseDefined(query.Status, out NeedLineStatus status))
        {
            needs = needs.Where(n => n.Status == status);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        return await NeedRead.ReadAsync(db, needs, health, ct);
    }
}

internal sealed class GetNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetNeedQuery, NeedDto>
{
    public async Task<Result<NeedDto>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        List<NeedDto> list = await NeedRead.ReadAsync(db, db.Needs.Where(n => n.Id == query.NeedId), health, ct);
        return list.Count == 0 ? Result.Failure<NeedDto>(CaseDataErrors.NeedNotFound) : list[0];
    }
}

// ─── needs: writes ───────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Shared by every need write: the need's derived status/costs (H3) and the family's totals (F8), after a flush
/// (the lines are read back from the database).</summary>
internal static class NeedWrites
{
    public static async Task RecomputeAsync(BeneficiariesDbContext db, Need need, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        List<NeedLine> lines = await db.NeedLines.Where(l => l.NeedId == need.Id).ToListAsync(ct);
        need.Recompute(lines);
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
    }

    /// <summary>Loads a line with its need for a write: 404 when missing or (without Health) sensitive. Takes the family key
    /// first (family → person order).</summary>
    public static async Task<Result<(NeedLine Line, Need Need)>> LoadLineAsync(BeneficiariesDbContext db, Guid lineId, bool health, CancellationToken ct)
    {
        Guid? familyId = await (from l in db.NeedLines join n in db.Needs on l.NeedId equals n.Id where l.Id == lineId select (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);
        if (familyId is null)
        {
            return Result.Failure<(NeedLine, Need)>(CaseDataErrors.NeedLineNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        NeedLine? line = await db.NeedLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
        Need? need = line is null ? null : await db.Needs.FirstOrDefaultAsync(n => n.Id == line.NeedId, ct);
        if (need is not null && need.FamilyId != familyId)
        {
            // FC-FIX-1: a move committed between the unlocked read and the key - take the new family's key too.
            await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(need.FamilyId)], ct);
            await db.Entry(need).ReloadAsync(ct);
            await db.Entry(line!).ReloadAsync(ct);
        }

        if (line is null || need is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct))
        {
            return Result.Failure<(NeedLine, Need)>(CaseDataErrors.NeedLineNotFound);
        }

        return (line, need);
    }

    public static async Task<Result<Need>> LoadNeedAsync(BeneficiariesDbContext db, Guid needId, bool health, CancellationToken ct)
    {
        Guid? familyId = await db.Needs.Where(n => n.Id == needId).Select(n => (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);
        if (familyId is null)
        {
            return Result.Failure<Need>(CaseDataErrors.NeedNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        Need? need = await db.Needs.FirstOrDefaultAsync(n => n.Id == needId, ct);
        if (need is not null && need.FamilyId != familyId)
        {
            // FC-FIX-1: moved between the unlocked read and the key.
            await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(need.FamilyId)], ct);
            await db.Entry(need).ReloadAsync(ct);
        }

        return need is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct)
            ? Result.Failure<Need>(CaseDataErrors.NeedNotFound)
            : need;
    }

    /// <summary>The line's category: a SELECTABLE, active node under the root (H2; the root itself if it is selectable).</summary>
    public static Result CheckCategory(NeedTreeIndex tree, Guid rootId, Guid categoryId, Guid? current)
    {
        if (!tree.ById.TryGetValue(categoryId, out NeedCategory? c) || !c.IsSelectable || !tree.IsUnder(c, rootId))
        {
            return Result.Failure(CaseDataErrors.NeedCategoryNotSelectable);
        }

        return !c.IsActive && categoryId != current ? Result.Failure(CaseDataErrors.NeedCategoryInactive) : Result.Success();
    }

    public static Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> Values(
        NeedCategory category, decimal? quantity, decimal? unitCost, string? frequency, string? priority)
    {
        if (!NeedEnums.TryParse(frequency, NeedFrequency.OneTime, out NeedFrequency f) || !NeedEnums.TryParse(priority, NeedPriority.Normal, out NeedPriority p))
        {
            return Result.Failure<(decimal, decimal, NeedFrequency, NeedPriority)>(CaseDataErrors.EnumInvalid);
        }

        return (quantity ?? 1m, unitCost ?? category.DefaultUnitCost ?? 0m, f, p);
    }
}

internal sealed class NeedLineInputValidator : AbstractValidator<AddNeedLineCommand>
{
    public NeedLineInputValidator()
    {
        RuleFor(c => c.Line).NotNull();
        RuleFor(c => c.Line.RootId).NotEmpty().WithMessage("اختر التصنيف الرئيسي.").When(c => c.Line is not null);
        RuleFor(c => c.Line.CategoryId).NotEmpty().WithMessage("اختر البند.").When(c => c.Line is not null);
        RuleFor(c => c.Line.Description).MaximumLength(NeedLine.DescriptionMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Quantity).GreaterThan(0).LessThanOrEqualTo(100_000).PrecisionScale(10, 2, true).When(c => c.Line?.Quantity is not null)
            .WithMessage("الكمية رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Line.UnitCost).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).When(c => c.Line?.UnitCost is not null)
            .WithMessage("تكلفة الوحدة رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Line.Unit).MaximumLength(NeedLine.UnitMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.ProviderOrPlace).MaximumLength(NeedLine.ProviderMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Notes).MaximumLength(NeedLine.NotesMax).When(c => c.Line is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/need-lines</c> (H2/H4): the root (level 1, active),
/// a selectable node under it, the target rule (Family: no person; Beneficiary: a person; Either: optional), the person an
/// active member, the root's minimum age and social statuses (N5: marriage from 16, singles). The line joins the open need
/// of (family, person, root) or opens one (<c>NED_</c>), all under the family key so two adds can't open two needs.</summary>
internal sealed class AddNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddNeedLineCommand, AddNeedLineResult>
{
    public async Task<Result<AddNeedLineResult>> HandleAsync(AddNeedLineCommand command, CancellationToken ct = default)
    {
        NeedLineInput input = command.Line;
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        var family = await db.Families.Where(f => f.Id == command.FamilyId).Select(f => new { f.MergedIntoId }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return Result.Failure<AddNeedLineResult>(FamilyErrors.NotFound);
        }

        if (family.MergedIntoId is not null)
        {
            return Result.Failure<AddNeedLineResult>(FamilyErrors.AlreadyMerged);
        }

        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        if (!tree.ById.TryGetValue(input.RootId, out NeedCategory? root) || root.Level != 1)
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedRootRequired);
        }

        if (root.IsSensitive && !health)
        {
            // FC-FIX-2 (R-M6, ERD rule 13): a sensitive root answers like an unknown one - the answer never says it is medical.
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedRootRequired);
        }

        if (!root.IsActive)
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedCategoryInactive);
        }

        Result category = NeedWrites.CheckCategory(tree, root.Id, input.CategoryId, null);
        if (category.IsFailure)
        {
            return Result.Failure<AddNeedLineResult>(category.Error);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result target = await CheckTargetAsync(root, command.FamilyId, input.BeneficiaryId, today, ct);
        if (target.IsFailure)
        {
            return Result.Failure<AddNeedLineResult>(target.Error);
        }

        Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> values =
            NeedWrites.Values(tree.ById[input.CategoryId], input.Quantity, input.UnitCost, input.Frequency, input.Priority);
        if (values.IsFailure || !NeedEnums.TryParse(input.Status, NeedLineStatus.Open, out NeedLineStatus status))
        {
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.EnumInvalid);
        }

        if (status is not (NeedLineStatus.Open or NeedLineStatus.Waiting))
        {
            // FC-FIX-2 (R-M1, the prototype): a new line is Open or «انتظار (غير متاح حاليًا)»; Cancelled and Fulfilled
            // are reached through the status change, with their reason.
            return Result.Failure<AddNeedLineResult>(CaseDataErrors.NeedLineMustStartOpen);
        }

        Need? need = await db.Needs.FirstOrDefaultAsync(
            n => n.FamilyId == command.FamilyId && n.BeneficiaryId == input.BeneficiaryId && n.CategoryId == root.Id
                && (n.Status == NeedLineStatus.Open || n.Status == NeedLineStatus.Waiting || n.Status == NeedLineStatus.InProgress), ct);
        bool created = need is null;
        if (need is null)
        {
            string number = await DocumentNumbering.NextAsync(db, "need_number_seq", "NED", 6, ct);
            need = Need.Create(number, command.FamilyId, input.BeneficiaryId, root.Id, values.Value.Prio, today);
            db.Needs.Add(need);
        }

        var line = NeedLine.Create(need.Id, input.CategoryId, today);
        Result updated2 = line.Update(input.CategoryId, input.Description, values.Value.Qty, input.Unit ?? tree.ById[input.CategoryId].DefaultUnit, values.Value.Cost,
            values.Value.Freq, input.StartDate, input.NeededBy, input.ProviderOrPlace, values.Value.Prio, input.Notes);
        if (updated2.IsFailure)
        {
            return updated2.Error;
        }

        if (status == NeedLineStatus.Waiting)
        {
            // FC-FIX-2 (R-M1): the prototype's add as Waiting - the reason «غير متاح حاليًا», and the waiting prompt's two marks.
            line.ChangeStatus(NeedLineStatus.Waiting, today, NeedWaiting.AddedWaitingReason);
            await db.SaveChangesAsync(ct); // a new need must exist before the family/person marks read it (sensitive check)
            Result marked = await NeedWaiting.MarkAsync(
                db, need, NeedWaiting.AddedWaitingReason, input.MarkBeneficiaryWaiting, input.MarkFamilyWaiting, today, ct);
            if (marked.IsFailure)
            {
                return Result.Failure<AddNeedLineResult>(marked.Error);
            }
        }

        db.NeedLines.Add(line);
        await NeedWrites.RecomputeAsync(db, need, ct);
        return new AddNeedLineResult(need.Id, need.NeedNumber, created, line.Id);
    }

    private async Task<Result> CheckTargetAsync(NeedCategory root, Guid familyId, Guid? beneficiaryId, DateOnly today, CancellationToken ct)
    {
        if (root.Target == NeedTarget.Family && beneficiaryId is not null)
        {
            return Result.Failure(CaseDataErrors.NeedTargetFamilyOnly);
        }

        if (root.Target == NeedTarget.Beneficiary && beneficiaryId is null)
        {
            return Result.Failure(CaseDataErrors.NeedTargetBeneficiaryOnly);
        }

        if (beneficiaryId is not Guid personId)
        {
            return Result.Success();
        }

        var person = await db.Beneficiaries.Where(b => b.Id == personId && b.FamilyId == familyId && b.Status == BeneficiaryStatus.Active)
            .Select(b => new { b.DateOfBirth, b.SocialStatusId }).FirstOrDefaultAsync(ct);
        if (person is null)
        {
            return Result.Failure(CaseDataErrors.NeedBeneficiaryNotInFamily);
        }

        if (root.MinAge is short min && (IdentityRules.AgeYears(person.DateOfBirth, today) ?? -1) < min)
        {
            return Result.Failure(CaseDataErrors.NeedMinAge);
        }

        IReadOnlyList<Guid> allowed = NeedTreeIndex.StatusIds(root);
        return allowed.Count > 0 && (person.SocialStatusId is not Guid s || !allowed.Contains(s))
            ? Result.Failure(CaseDataErrors.NeedSocialStatus)
            : Result.Success();
    }
}

internal sealed class UpdateNeedLineValidator : AbstractValidator<UpdateNeedLineCommand>
{
    public UpdateNeedLineValidator()
    {
        RuleFor(c => c.Line).NotNull();
        RuleFor(c => c.Line.Description).MaximumLength(NeedLine.DescriptionMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Quantity).GreaterThan(0).LessThanOrEqualTo(100_000).PrecisionScale(10, 2, true).When(c => c.Line?.Quantity is not null);
        RuleFor(c => c.Line.UnitCost).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).When(c => c.Line?.UnitCost is not null);
        RuleFor(c => c.Line.Unit).MaximumLength(NeedLine.UnitMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.ProviderOrPlace).MaximumLength(NeedLine.ProviderMax).When(c => c.Line is not null);
        RuleFor(c => c.Line.Notes).MaximumLength(NeedLine.NotesMax).When(c => c.Line is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. A fulfilled or cancelled line is not edited (change its status first, 409);
/// the category stays under the need's root.</summary>
internal sealed class UpdateNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedLineCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedLineCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        (NeedLine line, Need need) = loaded.Value;
        NeedLineEdit e = command.Line;
        if (line.Status is NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled)
        {
            // ERD rule 10: locked except the notes.
            bool same = e.CategoryId == line.CategoryId && (e.Description ?? "").Trim() == (line.Description ?? "")
                && (e.Quantity ?? line.Quantity) == line.Quantity && (e.UnitCost ?? line.UnitCost) == line.UnitCost
                && (e.Unit ?? "").Trim() == (line.Unit ?? "") && (e.Frequency is null || e.Frequency == line.Frequency.ToString())
                && e.StartDate == line.StartDate && e.NeededBy == line.NeededBy && (e.ProviderOrPlace ?? "").Trim() == (line.ProviderOrPlace ?? "")
                && (e.Priority is null || e.Priority == line.Priority.ToString());
            if (!same)
            {
                return Result.Failure(CaseDataErrors.NeedLineClosed);
            }

            line.SetNotes(e.Notes);
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        Result category = NeedWrites.CheckCategory(tree, need.CategoryId, e.CategoryId, line.CategoryId);
        if (category.IsFailure)
        {
            return category;
        }

        Result<(decimal Qty, decimal Cost, NeedFrequency Freq, NeedPriority Prio)> values =
            NeedWrites.Values(tree.ById[e.CategoryId], e.Quantity ?? line.Quantity, e.UnitCost ?? line.UnitCost, e.Frequency, e.Priority); // FC-FIX-2: an omitted value keeps the line's own (rule 9)
        if (values.IsFailure)
        {
            return values;
        }

        Result updated = line.Update(e.CategoryId, e.Description, values.Value.Qty, e.Unit, values.Value.Cost, values.Value.Freq, e.StartDate, e.NeededBy,
            e.ProviderOrPlace, values.Value.Prio, e.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return Result.Success();
    }
}

internal sealed class ChangeNeedLineStatusValidator : AbstractValidator<ChangeNeedLineStatusCommand>
{
    public ChangeNeedLineStatusValidator()
    {
        RuleFor(c => c.Request).NotNull();
        RuleFor(c => c.Request.Note).MaximumLength(NeedLine.StatusNoteMax).When(c => c.Request is not null);
    }
}

/// <summary>Inventory.Beneficiaries.Update. H3: the line carries the status (with its date and note); the need's is derived.
/// Waiting and Cancelled need a reason (3..300). W3: with Waiting, the caller may also mark the need's person waiting and/or
/// the family «قائمة انتظار» - only when asked, never automatically.</summary>
internal sealed class ChangeNeedLineStatusHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeNeedLineStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeNeedLineStatusCommand command, CancellationToken ct = default)
    {
        NeedLineStatusRequest r = command.Request;
        if (!EnumInput.TryParseDefined(r.Status, out NeedLineStatus status))
        {
            return Result.Failure(CaseDataErrors.NeedLineStatusInvalid);
        }

        string? note = r.Note?.Trim();
        if (status is NeedLineStatus.Waiting or NeedLineStatus.Cancelled && (note is null || note.Length < 3))
        {
            return Result.Failure(CaseDataErrors.NeedNoteRequired);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        (NeedLine line, Need need) = loaded.Value;
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (status is not (NeedLineStatus.Cancelled or NeedLineStatus.Fulfilled) && line.Status is NeedLineStatus.Cancelled or NeedLineStatus.Fulfilled
            && need.BeneficiaryId is Guid owner
            && !await db.Beneficiaries.AnyAsync(b => b.Id == owner && b.Status == BeneficiaryStatus.Active, ct))
        {
            // FC-FIX-1: a line closed because its person died or left stays closed.
            return Result.Failure(CaseDataErrors.NeedBeneficiaryNotActive);
        }

        if (status == NeedLineStatus.Waiting)
        {
            Result marked = await NeedWaiting.MarkAsync(db, need, note!, r.MarkBeneficiaryWaiting, r.MarkFamilyWaiting, today, ct);
            if (marked.IsFailure)
            {
                return marked;
            }
        }

        // FC-FIX-2 (R-H2, owner decision D-19): a closed line may be reopened. When the person already has another open need
        // under the same root (one open need per family, person and root - UX_Needs_OneOpenPerRoot), the line moves into
        // it; otherwise its own need reopens through the derived status. Under the family key, like every need write.
        Need? previous = null;
        if (line.Status is NeedLineStatus.Fulfilled or NeedLineStatus.Cancelled && status is NeedLineStatus.Open or NeedLineStatus.Waiting or NeedLineStatus.InProgress)
        {
            Need? open = await db.Needs.FirstOrDefaultAsync(
                n => n.Id != need.Id && n.FamilyId == need.FamilyId && n.BeneficiaryId == need.BeneficiaryId && n.CategoryId == need.CategoryId
                    && (n.Status == NeedLineStatus.Open || n.Status == NeedLineStatus.Waiting || n.Status == NeedLineStatus.InProgress), ct);
            if (open is not null)
            {
                previous = need;
                line.MoveToNeed(open.Id);
                need = open;
            }
        }

        line.ChangeStatus(status, today, note);
        if (previous is not null)
        {
            await db.SaveChangesAsync(ct);
            if (!await db.NeedLines.AnyAsync(l => l.NeedId == previous.Id, ct))
            {
                // Its last line moved: the empty need goes (rule 16, like a line delete) and its documents follow the line.
                foreach (NeedDocument document in await db.NeedDocuments.Where(d => d.NeedId == previous.Id).ToListAsync(ct))
                {
                    document.MoveToNeed(need.Id);
                }

                db.Needs.Remove(previous);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await NeedWrites.RecomputeAsync(db, previous, ct);
            }
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return Result.Success();
    }

    /// <summary>FC-FIX-1 (H2): the person/family waiting reason when the line is medical.</summary>
    public const string SensitiveWaitingReason = NeedWaiting.SensitiveReason;
}

/// <summary>FC-FIX-2: what marking a line Waiting does to its person and family - shared by the status change and an add
/// as Waiting (the prototype's «انتظار (غير متاح حاليًا)»). FC-FIX-1 (H2, owner decision): a medical line's reason never
/// leaves the line - the person / family waiting reason, read with View alone, gets a fixed text instead.</summary>
internal static class NeedWaiting
{
    public const string SensitiveReason = "انتظار بند احتياج";

    /// <summary>The reason an add as Waiting records (the prototype's own text).</summary>
    public const string AddedWaitingReason = "غير متاح حاليًا";

    public static async Task<Result> MarkAsync(
        BeneficiariesDbContext db, Need need, string note, bool markPerson, bool markFamily, DateOnly today, CancellationToken ct)
    {
        if (!markPerson && !markFamily)
        {
            return Result.Success();
        }

        string copied = await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct) ? SensitiveReason : note;
        if (markPerson)
        {
            Beneficiary? person = need.BeneficiaryId is Guid pid
                ? await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == pid && b.Status == BeneficiaryStatus.Active, ct)
                : null;
            if (person is null)
            {
                return Result.Failure(CaseDataErrors.NeedBeneficiaryNotWaitable);
            }

            Result waiting = person.SetWaiting(true, today, copied);
            if (waiting.IsFailure)
            {
                return waiting.Error;
            }

        }

        if (markFamily)
        {
            Family family = await db.Families.FirstAsync(f => f.Id == need.FamilyId, ct);
            if (family.Status == FamilyStatus.Active)
            {
                family.ChangeStatus(FamilyStatus.Waiting, today, copied);
            }
        }

        return Result.Success();
    }
}

/// <summary>Inventory.Beneficiaries.Update. A data-entry fix (recorded BR-007 exception, ERD rule 16): only an OPEN line nothing refers to;
/// a need left with no line is removed with it, its documents included (FC-FIX-2).</summary>
internal sealed class DeleteNeedLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<DeleteNeedLineCommand>
{
    public async Task<Result> HandleAsync(DeleteNeedLineCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, command.LineId, health, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        (NeedLine line, Need need) = loaded.Value;
        bool used = line.Status != NeedLineStatus.Open || await db.FamilyIncomes.AnyAsync(m => m.NeedLineId == line.Id, ct)
            || await db.FamilyExpenses.AnyAsync(m => m.NeedLineId == line.Id, ct)
            || await db.NeedDocuments.AnyAsync(d => d.NeedLineId == line.Id, ct);
        if (used)
        {
            return Result.Failure(CaseDataErrors.NeedLineInUse);
        }

        db.NeedLines.Remove(line);
        await db.SaveChangesAsync(ct);
        if (!await db.NeedLines.AnyAsync(l => l.NeedId == need.Id, ct))
        {
            // FC-FIX-2 (R-M5, ERD rule 16): the need goes with its last line, need-level documents included - their links and
            // attachment rows are tracked deletes (audited); the files stay on disk (BR-007, like every removed attachment row).
            List<NeedDocument> documents = await db.NeedDocuments.Where(d => d.NeedId == need.Id).ToListAsync(ct);
            Guid[] attachmentIds = [.. documents.Select(d => d.AttachmentId)];
            db.NeedDocuments.RemoveRange(documents);
            db.Attachments.RemoveRange(await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(ct));
            db.Needs.Remove(need);
            await db.SaveChangesAsync(ct);
            await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
            return Result.Success();
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
        return Result.Success();
    }
}

internal sealed class UpdateNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedCommand command, CancellationToken ct = default)
    {
        if (!EnumInput.TryParseDefined(command.Request.Priority, out NeedPriority priority))
        {
            return Result.Failure(CaseDataErrors.EnumInvalid);
        }

        if (command.Request.Notes is { Length: > Need.NotesMax })
        {
            return Result.Failure(CaseDataErrors.NeedNotesTooLong);
        }

        Result<Need> need = await NeedWrites.LoadNeedAsync(db, command.NeedId, currentUser.HasPermission(BeneficiariesPermissions.Members.Health), ct);
        if (need.IsFailure)
        {
            return need;
        }

        need.Value!.Update(priority, command.Request.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ─── documents ───────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Inventory.Beneficiaries.Attachments.Manage. H5: a need's document is an ordinary family <see cref="Attachment"/>
/// (the same type and content checks, the same 50 cap, the same after-commit move) plus a <see cref="NeedDocument"/> link.</summary>
internal sealed class UploadNeedDocumentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFileStorage fileStorage, TimeProvider timeProvider, AttachmentUploadState uploadState)
    : ICommandHandler<UploadNeedDocumentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadNeedDocumentCommand command, CancellationToken ct = default)
    {
        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!AttachmentRules.Allowed.Contains(extension))
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentTypeNotAllowed);
        }

        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentContentMismatch);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        Result<Need> loaded = await NeedWrites.LoadNeedAsync(db, command.NeedId, health, ct);
        if (loaded.IsFailure)
        {
            return Result.Failure<Guid>(loaded.Error);
        }

        Need need = loaded.Value!;
        if (!await db.DocumentTypes.AnyAsync(t => t.Id == command.DocumentTypeId && t.IsActive, ct))
        {
            return Result.Failure<Guid>(CaseDataErrors.DocumentTypeNotFound);
        }

        if (command.NeedLineId is Guid lineId && !await db.NeedLines.AnyAsync(l => l.Id == lineId && l.NeedId == need.Id, ct))
        {
            return Result.Failure<Guid>(CaseDataErrors.NeedLineNotFound);
        }

        await AdvisoryLock.AcquireXactAsync(db, [AttachmentLock.KeyFor(need.FamilyId)], ct);
        if (await db.Attachments.CountAsync(a => a.FamilyId == need.FamilyId, ct) >= Attachment.MaxPerFamily)
        {
            return Result.Failure<Guid>(FamilyErrors.AttachmentLimit);
        }

        string title = string.IsNullOrWhiteSpace(command.Title)
            ? $"{need.NeedNumber} — {await db.DocumentTypes.Where(t => t.Id == command.DocumentTypeId).Select(t => t.NameAr).FirstAsync(ct)}"
            : command.Title.Trim();
        PendingFileWrite pending = await fileStorage.WriteTempAsync("Beneficiaries", "Beneficiary", need.FamilyId, extension, command.Content, ct);
        Result<Attachment> created = Attachment.Create(
            need.FamilyId, title.Length > Attachment.MaxTitleLength ? title[..Attachment.MaxTitleLength] : title, Path.GetFileName(command.OriginalFileName),
            FileSignatures.ContentTypeFor(extension), command.Content.LongLength, pending.RelativePath, pending.Sha256, AttachmentRules.IsImage(extension),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (created.IsFailure)
        {
            await fileStorage.DeleteAsync(pending, ct);
            return created.Error;
        }

        Attachment attachment = created.Value!;
        attachment.AboutBeneficiary(need.BeneficiaryId); // ERD rule 14: stored with the need's family AND person
        db.Attachments.Add(attachment);
        var document = NeedDocument.Create(need.Id, command.NeedLineId, attachment.Id, command.DocumentTypeId, command.DocumentDate, command.Note);
        db.NeedDocuments.Add(document);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(pending, ct);
            throw;
        }

        uploadState.Pending = pending;
        return Result.Success(document.Id);
    }
}

/// <summary>Inventory.Beneficiaries.Attachments.Manage. The link and its attachment row go (the BS-A3 attachment exception);
/// the endpoint deletes the file after commit.</summary>
internal sealed class DeleteNeedDocumentHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<DeleteNeedDocumentCommand, string>
{
    public async Task<Result<string>> HandleAsync(DeleteNeedDocumentCommand command, CancellationToken ct = default)
    {
        Result<Need> loaded = await NeedWrites.LoadNeedAsync(db, command.NeedId, currentUser.HasPermission(BeneficiariesPermissions.Members.Health), ct);
        if (loaded.IsFailure)
        {
            return Result.Failure<string>(loaded.Error);
        }

        NeedDocument? document = await db.NeedDocuments.FirstOrDefaultAsync(d => d.Id == command.DocumentId && d.NeedId == command.NeedId, ct);
        Attachment? attachment = document is null ? null : await db.Attachments.FirstOrDefaultAsync(a => a.Id == document.AttachmentId, ct);
        if (document is null || attachment is null)
        {
            return Result.Failure<string>(CaseDataErrors.NeedDocumentNotFound);
        }

        db.NeedDocuments.Remove(document);
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return attachment.StoragePath;
    }
}

// ─── waiting list ────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Inventory.Beneficiaries.View. Waiting families (status Waiting), people (IsWaiting) and need lines (Waiting),
/// by priority then longest waiting first (ERD rule 12); sensitive lines need Health. Lists of this size are read whole and paged in memory.</summary>
internal sealed class GetWaitingListHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetWaitingListQuery, IReadOnlyList<WaitingItem>>
{
    public async Task<Result<IReadOnlyList<WaitingItem>>> HandleAsync(GetWaitingListQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        (List<WaitingItem> items, int total) = await WaitingList.ReadAsync(db, query, health, today, ct);
        return new PagedList<WaitingItem>(items, total);
    }
}

/// <summary>FC A3 (plan §4) - FC-FIX-2 (Part B): the search, the order and the page are SQL (one count + one page query per
/// kind), never the whole list read and cut in memory. Order: the family's priority rank (none last), then the oldest, then
/// the number; a line list orders by the line's own priority first. The search (escaped, <c>ILIKE</c>) matches the family's
/// name or number, the person's name, or the need number.</summary>
internal static class WaitingList
{
    // IDE0031 suggests p?.Rank - not allowed in an expression tree (EF translates these selects).
#pragma warning disable IDE0031
    public static async Task<(List<WaitingItem> Items, int Total)> ReadAsync(
        BeneficiariesDbContext db, GetWaitingListQuery query, bool health, DateOnly today, CancellationToken ct)
    {
        int Days(DateOnly? since) => since is DateOnly s ? Math.Max(0, today.DayNumber - s.DayNumber) : 0;
        string? like = LikePattern.Contains(query.SearchText);
        int? skip = query.Page is int page ? page * (query.PageSize ?? 50) : null;
        int take = query.PageSize ?? 50;
        switch (query.Kind)
        {
            case "family":
                {
                    var rows = from f in db.Families
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               where f.Status == FamilyStatus.Waiting
                               select new { f, p };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.f.StatusSince != null).ThenBy(x => x.f.StatusSince)
                        .ThenBy(x => x.f.FamilyNumber);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new { x.f.Id, x.f.FamilyNumber, x.f.NameAr, x.f.StatusSince, x.f.StatusReason, P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken) })
                        .ToListAsync(ct);
                    return ([.. list.Select(f => new WaitingItem("family", f.Id, f.FamilyNumber, f.NameAr, null, null, null, null, null, null,
                    f.StatusSince, f.StatusReason, Days(f.StatusSince), f.P))], total);
                }

            case "beneficiary":
                {
                    var rows = from b in db.Beneficiaries
                               join f in db.Families on b.FamilyId equals f.Id
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               where b.IsWaiting
                               select new { b, f, p };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar)
                            || EF.Functions.ILike(x.b.FullNameAr, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.WaitingSince != null).ThenBy(x => x.b.WaitingSince)
                        .ThenBy(x => x.f.FamilyNumber).ThenBy(x => x.b.BeneficiaryNumber);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new { x.f.Id, x.f.FamilyNumber, x.f.NameAr, PersonId = x.b.Id, x.b.FullNameAr, x.b.WaitingSince, x.b.WaitingReason, P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken) })
                        .ToListAsync(ct);
                    return ([.. list.Select(p => new WaitingItem("beneficiary", p.Id, p.FamilyNumber, p.NameAr, p.PersonId, p.FullNameAr, null, null, null, null,
                    p.WaitingSince, p.WaitingReason, Days(p.WaitingSince), p.P))], total);
                }

            default:
                {
                    IQueryable<Guid> sensitive = SensitiveNeeds.NeedIds(db);
                    var rows = from l in db.NeedLines
                               join n in db.Needs on l.NeedId equals n.Id
                               join f in db.Families on n.FamilyId equals f.Id
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               join b in db.Beneficiaries on n.BeneficiaryId equals b.Id into bj
                               from b in bj.DefaultIfEmpty()
                               where l.Status == NeedLineStatus.Waiting && (health || !sensitive.Contains(n.Id))
                               select new { l, n, f, p, b };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar)
                            || x.b != null && EF.Functions.ILike(x.b.FullNameAr, like, LikePattern.EscapeChar)
                            || EF.Functions.ILike(x.n.NeedNumber, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.l.Priority).ThenBy(x => x.l.StatusDate).ThenBy(x => x.n.NeedNumber).ThenBy(x => x.l.Id);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new
                        {
                            x.f.Id,
                            x.f.FamilyNumber,
                            x.f.NameAr,
                            x.n.BeneficiaryId,
                            PersonName = x.b != null ? x.b.FullNameAr : null,
                            NeedId = x.n.Id,
                            x.n.NeedNumber,
                            LineId = x.l.Id,
                            x.l.CategoryId,
                            x.l.StatusDate,
                            x.l.StatusNote,
                            x.l.Priority,
                            P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken),
                        })
                        .ToListAsync(ct);
                    NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
                    return ([.. list.Select(l => new WaitingItem("line", l.Id, l.FamilyNumber, l.NameAr, l.BeneficiaryId, l.PersonName, l.NeedId, l.LineId,
                    l.NeedNumber, tree.Path(l.CategoryId), l.StatusDate, l.StatusNote, Days(l.StatusDate), l.P, l.Priority.ToString()))], total);
                }
        }
    }
#pragma warning restore IDE0031
}

internal sealed class GetWaitingListValidator : AbstractValidator<GetWaitingListQuery>
{
    public GetWaitingListValidator()
    {
        RuleFor(q => q.Kind).Must(k => k is "family" or "beneficiary" or "line").WithMessage("النوع: family أو beneficiary أو line.");
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0).When(q => q.Page is not null);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 500).When(q => q.PageSize is not null);
    }
}

internal sealed class GetWaitingCountsHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetWaitingCountsQuery, WaitingCounts>
{
    public async Task<Result<WaitingCounts>> HandleAsync(GetWaitingCountsQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        int families = await db.Families.CountAsync(f => f.Status == FamilyStatus.Waiting, ct);
        int people = await db.Beneficiaries.CountAsync(b => b.IsWaiting, ct);
        IQueryable<Guid> sensitive = SensitiveNeeds.NeedIds(db);
        int lines = await db.NeedLines.CountAsync(l => l.Status == NeedLineStatus.Waiting && (health || !sensitive.Contains(l.NeedId)), ct);
        return new WaitingCounts(families, people, lines, families + people + lines);
    }
}

/// <summary>ERD rule 15: on death or leaving, the person's open lines are cancelled («وفاة» / «ترك الأسرة») and their needs
/// recomputed (the waiting flag is cleared by the status change itself).</summary>
internal static class NeedLifecycle
{
    public static async Task CancelOpenLinesAsync(BeneficiariesDbContext db, Guid personId, BeneficiaryStatus status, DateOnly date, CancellationToken ct)
    {
        if (status == BeneficiaryStatus.Active)
        {
            return;
        }

        string note = status == BeneficiaryStatus.Deceased ? "وفاة" : "ترك الأسرة";
        List<Need> needs = await db.Needs.Where(n => n.BeneficiaryId == personId).ToListAsync(ct);
        Guid[] needIds = [.. needs.Select(n => n.Id)];
        ILookup<Guid, NeedLine> byNeed = (await db.NeedLines.Where(l => needIds.Contains(l.NeedId)).ToListAsync(ct)).ToLookup(l => l.NeedId);
        foreach (Need need in needs)
        {
            List<NeedLine> lines = [.. byNeed[need.Id]];
            List<NeedLine> open = [.. lines.Where(l => l.IsOpen)];
            if (open.Count == 0)
            {
                continue;
            }

            foreach (NeedLine line in open)
            {
                line.ChangeStatus(NeedLineStatus.Cancelled, date, note);
            }

            need.Recompute(lines);
        }

        await db.SaveChangesAsync(ct);
    }
}
