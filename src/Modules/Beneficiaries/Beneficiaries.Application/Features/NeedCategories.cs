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

/// <summary>The tree (Settings: <c>Beneficiaries.Settings.Manage</c>; picker: <c>Inventory.Beneficiaries.View</c>). A sensitive root and its
/// branch are absent without <c>Members.Health</c> (F4 - medical roots are health data, even in Settings).</summary>
internal sealed class GetNeedTreeHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetNeedTreeQuery, IReadOnlyList<NeedCategoryNode>>
{
    public async Task<Result<IReadOnlyList<NeedCategoryNode>>> HandleAsync(GetNeedTreeQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        List<NeedCategory> visible = [.. tree.All.Where(c => (query.IncludeInactive || c.IsActive) && (health || !tree.Root(c).IsSensitive))];
        ILookup<Guid?, NeedCategory> children = visible.ToLookup(c => c.ParentId);
        NeedCategoryNode Map(NeedCategory c) => new(
            c.Id, c.ParentId, c.NameAr, c.Level, c.Target?.ToString(), c.Target is NeedTarget t ? NeedLabels.Ar(t) : null, c.IsSensitive, c.MinAge,
            NeedTreeIndex.StatusIds(c), c.IsSelectable, c.DefaultUnit, c.DefaultUnitCost, c.SortOrder, c.IsActive,
            [.. children[c.Id].OrderBy(x => x.SortOrder).ThenBy(x => x.NameAr, StringComparer.Ordinal).Select(Map)], c.IsSponsorable);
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

        if (!string.IsNullOrWhiteSpace(r.Target) || r.IsSensitive || r.IsSponsorable || r.MinAge is not null || r.SocialStatusIds is { Count: > 0 })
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

/// <summary>Beneficiaries.Settings.Manage. A root (no parent) or a child under a level-1/2 node (≤ 3 levels, H1).</summary>
internal sealed class CreateNeedCategoryHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<CreateNeedCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateNeedCategoryCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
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

        Result sponsorable = category.Value!.SetSponsorable(r.IsSponsorable);
        if (sponsorable.IsFailure)
        {
            return sponsorable.Error;
        }

        await db.SaveChangesAsync(ct);
        return category.Value!.Id;
    }
}

/// <summary>Beneficiaries.Settings.Manage. The parent never changes (no move across roots once used, schema §8).</summary>
internal sealed class UpdateNeedCategoryHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<UpdateNeedCategoryCommand>
{
    private static bool SameStatuses(string? a, string? b)
    {
        static HashSet<Guid> Parse(string? json) => string.IsNullOrWhiteSpace(json) ? [] : [.. JsonSerializer.Deserialize<Guid[]>(json) ?? []];
        return Parse(a).SetEquals(Parse(b));
    }

    public async Task<Result> HandleAsync(UpdateNeedCategoryCommand command, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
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
                || !SameStatuses(rules.Value.Statuses, category.SocialStatusFilter)
                // RVF: a used root can't stop being sponsorable - its lines would drop out of «بنود الكفالة» under live sponsorships.
                || category.IsSponsorable && !r.IsSponsorable))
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

            Result sponsorable = category.SetSponsorable(r.IsSponsorable);
            if (sponsorable.IsFailure)
            {
                return sponsorable.Error;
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
        bool health = currentUser.HasHealth();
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
