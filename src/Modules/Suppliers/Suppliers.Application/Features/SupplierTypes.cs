using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain.Errors;
using Suppliers.Domain.Types;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

/// <summary>PNK D13: the supplier types (list, create, edit, reorder, activate / deactivate - never deleted) and the rules that
/// say which types each feature allows. Every write takes <see cref="TypesKey"/> first, so the name, order and rule checks
/// serialise. Order rules are the J lookup rules (max + 1, a taken order 409, the deferred unique constraint at commit).</summary>
internal static class SupplierTypeLocks
{
    public const long TypesKey = 0x5354_0000_0000_0001; // "ST"

    public static Task LockAsync(SuppliersDbContext db, CancellationToken ct) => AdvisoryLock.AcquireXactAsync(db, [TypesKey], ct);

    public static async Task<bool> NameTakenAsync(SuppliersDbContext db, string name, Guid? exceptId, CancellationToken ct)
    {
        string wanted = SupplierType.Normalize(name);
        List<string> names = await db.SupplierTypes.Where(t => exceptId == null || t.Id != exceptId).Select(t => t.NameAr).ToListAsync(ct);
        return names.Any(n => SupplierType.Normalize(n) == wanted);
    }

    public static async Task<string?> OrderHolderAsync(SuppliersDbContext db, int sortOrder, Guid? exceptId, CancellationToken ct) =>
        await db.SupplierTypes.Where(t => t.SortOrder == sortOrder && (exceptId == null || t.Id != exceptId)).Select(t => t.NameAr).FirstOrDefaultAsync(ct);
}

internal sealed class GetSupplierTypesHandler(SuppliersDbContext db) : IQueryHandler<GetSupplierTypesQuery, IReadOnlyList<SupplierTypeItem>>
{
    public async Task<Result<IReadOnlyList<SupplierTypeItem>>> HandleAsync(GetSupplierTypesQuery query, CancellationToken ct = default)
    {
        var rows = await db.SupplierTypes.AsNoTracking()
            .Where(t => query.IncludeInactive || t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Code, t.NameAr, t.SortOrder, t.IsActive, Count = db.Suppliers.Count(s => s.SupplierTypeId == t.Id) })
            .ToListAsync(ct);
        ILookup<Guid, string> rules = (await db.SupplierTypeRules.AsNoTracking().ToListAsync(ct)).ToLookup(r => r.SupplierTypeId, r => r.Feature);
        return rows.Select(r => new SupplierTypeItem(
            r.Id, r.Code, r.NameAr, r.SortOrder, r.IsActive, r.Count,
            [.. SupplierFeatures.All.Where(f => rules[r.Id].Contains(f))])).ToList();
    }
}

internal sealed class CreateSupplierTypeValidator : AbstractValidator<CreateSupplierTypeCommand>
{
    public CreateSupplierTypeValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اكتب اسم النوع.").MaximumLength(100);
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000).When(c => c.SortOrder is not null);
    }
}

internal sealed class CreateSupplierTypeHandler(SuppliersDbContext db) : ICommandHandler<CreateSupplierTypeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSupplierTypeCommand command, CancellationToken ct = default)
    {
        await SupplierTypeLocks.LockAsync(db, ct);
        if (await SupplierTypeLocks.NameTakenAsync(db, command.NameAr, null, ct))
        {
            return SupplierErrors.TypeNameTaken;
        }

        int sortOrder;
        if (command.SortOrder is { } requested)
        {
            if (await SupplierTypeLocks.OrderHolderAsync(db, requested, null, ct) is { } holder)
            {
                return SupplierErrors.SortOrderTaken(requested, holder);
            }

            sortOrder = requested;
        }
        else
        {
            sortOrder = (await db.SupplierTypes.MaxAsync(t => (int?)t.SortOrder, ct) ?? 0) + 1;
        }

        long next = await db.Database.SqlQuery<long>($"SELECT nextval('sup.st_code_seq') AS \"Value\"").SingleAsync(ct);
        Result<SupplierType> created = SupplierType.Create($"ST-{next:0000}", command.NameAr, sortOrder).AddTo(db.SupplierTypes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateSupplierTypeValidator : AbstractValidator<UpdateSupplierTypeCommand>
{
    public UpdateSupplierTypeValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اكتب اسم النوع.").MaximumLength(100);
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000);
    }
}

internal sealed class UpdateSupplierTypeHandler(SuppliersDbContext db) : ICommandHandler<UpdateSupplierTypeCommand>
{
    public async Task<Result> HandleAsync(UpdateSupplierTypeCommand command, CancellationToken ct = default)
    {
        await SupplierTypeLocks.LockAsync(db, ct);
        SupplierType? type = await db.SupplierTypes.FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (type is null)
        {
            return SupplierErrors.TypeNotFound;
        }

        if (await SupplierTypeLocks.NameTakenAsync(db, command.NameAr, type.Id, ct))
        {
            return SupplierErrors.TypeNameTaken;
        }

        if (command.SortOrder != type.SortOrder && await SupplierTypeLocks.OrderHolderAsync(db, command.SortOrder, type.Id, ct) is { } holder)
        {
            return SupplierErrors.SortOrderTaken(command.SortOrder, holder);
        }

        Result updated = type.Update(command.NameAr, command.SortOrder);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetSupplierTypeActiveHandler(SuppliersDbContext db) : ICommandHandler<SetSupplierTypeActiveCommand>
{
    public async Task<Result> HandleAsync(SetSupplierTypeActiveCommand command, CancellationToken ct = default)
    {
        await SupplierTypeLocks.LockAsync(db, ct);
        SupplierType? type = await db.SupplierTypes.FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (type is null)
        {
            return SupplierErrors.TypeNotFound;
        }

        if (!command.IsActive)
        {
            // A rule must keep at least one active type.
            List<string> features = await db.SupplierTypeRules.Where(r => r.SupplierTypeId == type.Id).Select(r => r.Feature).ToListAsync(ct);
            foreach (string feature in features)
            {
                bool another = await db.SupplierTypeRules.AnyAsync(
                    r => r.Feature == feature && r.SupplierTypeId != type.Id && db.SupplierTypes.Any(t => t.Id == r.SupplierTypeId && t.IsActive), ct);
                if (!another)
                {
                    return SupplierErrors.RuleEmpty;
                }
            }
        }

        // A supplier that already has the type keeps it; only new picks are refused.
        type.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReorderSupplierTypesHandler(SuppliersDbContext db) : ICommandHandler<ReorderSupplierTypesCommand>
{
    public async Task<Result> HandleAsync(ReorderSupplierTypesCommand command, CancellationToken ct = default)
    {
        IReadOnlyList<SupplierTypeOrder> items = command.Items ?? [];
        if (items.Count == 0 || items.Count > 1000
            || items.Select(i => i.Id).Distinct().Count() != items.Count
            || items.Select(i => i.SortOrder).Distinct().Count() != items.Count
            || items.Any(i => i.SortOrder < 1 || i.Id == Guid.Empty))
        {
            return SupplierErrors.ReorderInvalid;
        }

        await SupplierTypeLocks.LockAsync(db, ct);
        var wanted = items.ToDictionary(i => i.Id, i => i.SortOrder);
        List<Guid> ids = [.. wanted.Keys];
        List<SupplierType> rows = await db.SupplierTypes.Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (rows.Count != ids.Count)
        {
            return SupplierErrors.ReorderScope;
        }

        foreach (SupplierType row in rows)
        {
            row.MoveTo(wanted[row.Id]);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetSupplierTypeRulesHandler(SuppliersDbContext db) : IQueryHandler<GetSupplierTypeRulesQuery, IReadOnlyList<SupplierTypeRuleItem>>
{
    public async Task<Result<IReadOnlyList<SupplierTypeRuleItem>>> HandleAsync(GetSupplierTypeRulesQuery query, CancellationToken ct = default)
    {
        ILookup<string, Guid> rules = (await db.SupplierTypeRules.AsNoTracking().ToListAsync(ct)).ToLookup(r => r.Feature, r => r.SupplierTypeId);
        return SupplierFeatures.All.Select(f => new SupplierTypeRuleItem(f, SupplierFeatures.NameAr(f), [.. rules[f].OrderBy(id => id)])).ToList();
    }
}

/// <summary>PNK D13: replaces the type list of one feature's rule. PTY rule 10 follow-up: a type is taken OFF the rule only
/// while none of its suppliers (active or inactive - money can sit on an inactive sponsor) is still named under that feature
/// by another module's live usage (<see cref="ISupplierUsageProbe"/>: open documents, a party account with movement); else
/// 409 <c>SupplierType.RuleInUse</c> with the numbers, and nothing changes. Under the type key, which a supplier's own type
/// change takes too (<c>UpdateSupplierHandler</c>), so the two checks never miss each other.</summary>
internal sealed class SetSupplierTypeRuleHandler(SuppliersDbContext db, IEnumerable<ISupplierUsageProbe> probes)
    : ICommandHandler<SetSupplierTypeRuleCommand>
{
    public async Task<Result> HandleAsync(SetSupplierTypeRuleCommand command, CancellationToken ct = default)
    {
        if (!SupplierFeatures.IsKnown(command.Feature))
        {
            return SupplierErrors.FeatureUnknown;
        }

        List<Guid> ids = [.. (command.SupplierTypeIds ?? []).Where(id => id != Guid.Empty).Distinct()];
        await SupplierTypeLocks.LockAsync(db, ct);
        var types = await db.SupplierTypes.Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.IsActive }).ToListAsync(ct);
        if (types.Count != ids.Count)
        {
            return SupplierErrors.TypeNotFound;
        }

        if (!types.Any(t => t.IsActive))
        {
            return SupplierErrors.RuleEmpty;
        }

        // A configuration set, replaced as a whole (recorded BR-007 exception).
        List<SupplierTypeRule> current = await db.SupplierTypeRules.Where(r => r.Feature == command.Feature).ToListAsync(ct);
        Guid[] removed = [.. current.Select(r => r.SupplierTypeId).Where(id => !ids.Contains(id))];
        if (removed.Length > 0)
        {
            List<Guid> suppliers = await db.Suppliers.AsNoTracking()
                .Where(s => removed.Contains(s.SupplierTypeId)).Select(s => s.Id).ToListAsync(ct);
            SortedSet<string> inUse = new(StringComparer.Ordinal);
            foreach (Guid supplierId in suppliers)
            {
                foreach (ISupplierUsageProbe probe in probes)
                {
                    inUse.UnionWith((await probe.LiveUsageAsync(supplierId, ct))
                        .Where(u => u.Feature == command.Feature).Select(u => u.Number));
                }
            }

            if (inUse.Count > 0)
            {
                return SupplierErrors.TypeRuleInUse([.. inUse]);
            }
        }

        db.SupplierTypeRules.RemoveRange(current.Where(r => !ids.Contains(r.SupplierTypeId)));
        foreach (Guid id in ids.Where(id => current.All(r => r.SupplierTypeId != id)))
        {
            db.SupplierTypeRules.Add(new SupplierTypeRule(command.Feature, id));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
