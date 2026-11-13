using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Items;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Inventory.Application.Features.Items;

/// <summary>Loads a template, its attributes and the picked values, and runs <see cref="VariantGenerator"/>.</summary>
internal static class VariantPlanner
{
    public static async Task<Result<(Item Template, IReadOnlyList<VariantCombo> Combos)>> PlanAsync(
        InventoryDbContext db, Guid templateId, IReadOnlyCollection<Guid> valueIds, bool tracked, CancellationToken ct)
    {
        IQueryable<Item> items = tracked ? db.Items : db.Items.AsNoTracking();
        Item? template = await items.FirstOrDefaultAsync(i => i.Id == templateId, ct);
        if (template is null)
        {
            return Result.Failure<(Item, IReadOnlyList<VariantCombo>)>(ProductErrors.NotFound);
        }

        if (!template.IsTemplate)
        {
            return Result.Failure<(Item, IReadOnlyList<VariantCombo>)>(ItemErrors.VariantTemplateRequired);
        }

        var templateAttributes = await (
            from ta in db.ItemTemplateAttributes.AsNoTracking()
            join a in db.ItemAttributes.AsNoTracking() on ta.AttributeId equals a.Id
            where ta.TemplateId == templateId
            orderby ta.SortOrder
            select new { a.Id, a.NameAr, ta.SortOrder }).ToListAsync(ct);
        List<Guid> attributeIds = [.. templateAttributes.Select(a => a.Id)];

        List<Guid> distinct = [.. valueIds.Distinct()];
        List<ItemAttributeValue> values = await db.ItemAttributeValues.AsNoTracking().Where(v => distinct.Contains(v.Id)).ToListAsync(ct);
        if (values.Count != distinct.Count || values.Any(v => !v.IsActive || !attributeIds.Contains(v.AttributeId)))
        {
            return Result.Failure<(Item, IReadOnlyList<VariantCombo>)>(ItemErrors.VariantValueNotOfAttribute);
        }

        List<VariantAxis> axes = [.. templateAttributes
            .Where(a => values.Any(v => v.AttributeId == a.Id))
            .Select(a => new VariantAxis(a.Id, a.NameAr, a.SortOrder,
                [.. values.Where(v => v.AttributeId == a.Id).Select(v => new VariantValue(v.Id, v.Value, v.Code, v.SortOrder))]))];
        HashSet<string> existing = [.. await db.Items.AsNoTracking()
            .Where(v => v.VariantOfId == templateId && v.VariantKey != null).Select(v => v.VariantKey!).ToListAsync(ct)];

        Result<IReadOnlyList<VariantCombo>> combos = VariantGenerator.Generate(template.Code, template.NameAr, attributeIds, axes, existing);
        return combos.IsFailure
            ? Result.Failure<(Item, IReadOnlyList<VariantCombo>)>(combos.Error)
            : Result.Success<(Item, IReadOnlyList<VariantCombo>)>((template, combos.Value!));
    }
}

internal sealed class PreviewVariantsValidator : AbstractValidator<PreviewVariantsQuery>
{
    public PreviewVariantsValidator() =>
        RuleFor(q => q.ValueIds).NotEmpty().Must(v => v.Count <= 50).WithMessage("اختر من 1 إلى 50 قيمة.");
}

internal sealed class PreviewVariantsHandler(InventoryDbContext db) : IQueryHandler<PreviewVariantsQuery, IReadOnlyList<VariantPreviewRow>>
{
    public async Task<Result<IReadOnlyList<VariantPreviewRow>>> HandleAsync(PreviewVariantsQuery query, CancellationToken ct = default)
    {
        Result<(Item Template, IReadOnlyList<VariantCombo> Combos)> planned = await VariantPlanner.PlanAsync(db, query.TemplateId, query.ValueIds, tracked: false, ct);
        return planned.IsFailure
            ? Result.Failure<IReadOnlyList<VariantPreviewRow>>(planned.Error)
            : Result.Success<IReadOnlyList<VariantPreviewRow>>([.. planned.Value.Combos.Select(c =>
                new VariantPreviewRow(c.Code, c.NameAr, c.VariantKey, [.. c.Values.Select(v => v.ValueId)], c.Exists))]);
    }
}

internal sealed class CreateVariantsValidator : AbstractValidator<CreateVariantsCommand>
{
    public CreateVariantsValidator()
    {
        RuleFor(c => c.Combos).NotEmpty().Must(c => c.Count <= 200).WithMessage("من 1 إلى 200 تركيبة.");
        RuleForEach(c => c.Combos).Must(v => v.Count is > 0 and <= 5).WithMessage("كل تركيبة قيمة لكل سمة.");
    }
}

/// <summary>
/// Each combination must set exactly the template's attributes (Variant.MissingAttribute) and must not exist yet
/// (Variant.DuplicateCombination, 409 - the whole request fails). The template row is locked FOR UPDATE, and the partial
/// unique index UX_Items_VariantKey is the backstop for a race (a 23505 there is the same 409).
/// </summary>
internal sealed class CreateVariantsHandler(InventoryDbContext db) : ICommandHandler<CreateVariantsCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(CreateVariantsCommand command, CancellationToken ct = default)
    {
        await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM inv."Items" WHERE "Id" = {command.TemplateId} FOR UPDATE""").ToListAsync(ct);

        List<Guid> created = [];
        HashSet<string> seen = [];
        Item? templateRow = null;
        foreach (IReadOnlyList<Guid> combo in command.Combos)
        {
            Result<(Item Template, IReadOnlyList<VariantCombo> Combos)> planned = await VariantPlanner.PlanAsync(db, command.TemplateId, combo, tracked: true, ct);
            if (planned.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Guid>>(planned.Error);
            }

            if (planned.Value.Combos.Count != 1 || combo.Distinct().Count() != combo.Count)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ItemErrors.VariantMissingAttribute);
            }

            VariantCombo c = planned.Value.Combos[0];
            if (c.Exists || !seen.Add(c.VariantKey))
            {
                return Result.Failure<IReadOnlyList<Guid>>(ItemErrors.VariantDuplicateCombination);
            }

            templateRow = planned.Value.Template;
            if (!templateRow.IsActive)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ItemErrors.VariantTemplateRequired);
            }

            if (await db.Items.AnyAsync(i => i.Code == c.Code, ct))
            {
                return Result.Failure<IReadOnlyList<Guid>>(ProductErrors.SkuTaken);
            }

            Result<Item> variant = Item.CreateVariant(templateRow, c.Code, c.NameAr, c.VariantKey).AddTo(db.Items);
            if (variant.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Guid>>(variant.Error);
            }

            foreach (VariantValue value in c.Values)
            {
                Guid attributeId = await db.ItemAttributeValues.Where(v => v.Id == value.ValueId).Select(v => v.AttributeId).FirstAsync(ct);
                Result<ItemVariantAttribute> link = ItemVariantAttribute.Create(variant.Value!.Id, attributeId, value.ValueId).AddTo(db.ItemVariantAttributes);
                if (link.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<Guid>>(link.Error);
                }
            }

            created.Add(variant.Value!.Id);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UX_Items_VariantKey" })
        {
            return Result.Failure<IReadOnlyList<Guid>>(ItemErrors.VariantDuplicateCombination);
        }

        return Result.Success<IReadOnlyList<Guid>>(created);
    }
}
