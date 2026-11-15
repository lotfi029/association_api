using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Returns;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Materials;

/// <summary>KV2-K7: return and write-off rows with item names and line numbers - a fixed number of queries.</summary>
internal static class MaterialReads
{
    public static async Task<IReadOnlyList<KitchenReturnSummary>> ReturnsAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IQueryable<KitchenReturn> query, CancellationToken ct)
    {
        List<KitchenReturn> rows = await query.ApplyKitchenScope(kitchenContext).AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(r => r.Id)];
        List<KitchenReturnLine> lines = await db.KitchenReturnLines.AsNoTracking().Where(l => ids.Contains(l.ReturnId)).ToListAsync(ct);
        Dictionary<Guid, string> lineNumbers = await LineNumbersAsync(db, kitchenContext, rows.Select(r => r.LineId), ct);
        var names = (await stock.GetItemsAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        return [.. rows.Select(r => new KitchenReturnSummary(
            r.Id, r.Number, r.KitchenId, r.LineId, r.LineId is { } l ? lineNumbers.GetValueOrDefault(l) : null, r.TargetWarehouseId, r.Reason, r.Status.ToString(),
            r.TransferDocumentId, r.TransferDocumentNumber, r.ConfirmedAtUtc,
            [.. lines.Where(x => x.ReturnId == r.Id).Select(x => new MaterialQtyValue(x.ItemId, names.GetValueOrDefault(x.ItemId), x.Qty, x.Value))]))];
    }

    public static async Task<IReadOnlyList<MaterialWriteOffSummary>> WriteOffsAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IQueryable<MaterialWriteOff> query, CancellationToken ct)
    {
        List<MaterialWriteOff> rows = await query.ApplyKitchenScope(kitchenContext).AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(r => r.Id)];
        List<MaterialWriteOffLine> lines = await db.MaterialWriteOffLines.AsNoTracking().Where(l => ids.Contains(l.WriteOffId)).ToListAsync(ct);
        Dictionary<Guid, string> lineNumbers = await LineNumbersAsync(db, kitchenContext, rows.Select(r => r.LineId), ct);
        var names = (await stock.GetItemsAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        return [.. rows.Select(r => new MaterialWriteOffSummary(
            r.Id, r.Number, r.KitchenId, r.LineId, r.LineId is { } l ? lineNumbers.GetValueOrDefault(l) : null, r.Reason.ToString(), r.Notes, r.Status.ToString(),
            r.SaDocumentId, r.SaDocumentNumber, r.ConfirmedAtUtc,
            [.. lines.Where(x => x.WriteOffId == r.Id).Select(x => new MaterialQtyValue(x.ItemId, names.GetValueOrDefault(x.ItemId), x.Qty, x.Value))]))];
    }

    private static async Task<Dictionary<Guid, string>> LineNumbersAsync(KitchenDbContext db, IKitchenContext kitchenContext, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        List<Guid> list = [.. ids.Where(i => i != null).Select(i => i!.Value).Distinct()];
        return await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => list.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);
    }
}

internal sealed class GetKitchenReturnsHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetKitchenReturnsQuery, IReadOnlyList<KitchenReturnSummary>>
{
    public async Task<Result<IReadOnlyList<KitchenReturnSummary>>> HandleAsync(GetKitchenReturnsQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenReturn> rows = db.KitchenReturns.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            rows = rows.Where(r => r.KitchenId == k);
        }

        if (query.LineId is { } l)
        {
            rows = rows.Where(r => r.LineId == l);
        }

        bool cost = CostVisibility.Visible(currentUser);
        return Result.Success<IReadOnlyList<KitchenReturnSummary>>([.. (await MaterialReads.ReturnsAsync(db, kitchenContext, stock, rows.OrderByDescending(r => r.CreatedAtUtc).Take(500), ct)).Select(r => CostVisibility.Redact(r, cost))]);
    }
}

internal sealed class CreateMaterialWriteOffValidator : AbstractValidator<CreateMaterialWriteOffCommand>
{
    public CreateMaterialWriteOffValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out MaterialWriteOffReason _)).WithMessage("سبب الشطب غير صالح.");
        RuleFor(c => c.Notes).MaximumLength(500);
        RuleFor(c => c.Lines).NotEmpty().WithMessage("الشطب لا يحتوي على أصناف.").Must(l => l.Count <= 200);
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.Qty).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .LessThanOrEqualTo(1_000_000_000m).PrecisionScale(18, 3, true).WithMessage("الكمية بثلاثة أرقام عشرية على الأكثر."));
    }
}

/// <summary>KM-4: a Draft write-off (<c>KMW_</c>), optionally against a line of the kitchen; confirmed separately.</summary>
internal sealed class CreateMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CreateMaterialWriteOffCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMaterialWriteOffCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Guid seasonId;
        if (command.LineId is { } lineId)
        {
            var line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.Id == lineId && l.KitchenId == command.KitchenId)
                .Select(l => new { l.SeasonId }).FirstOrDefaultAsync(ct);
            if (line is null)
            {
                return LineErrors.NotFound;
            }

            seasonId = line.SeasonId;
        }
        else
        {
            Result<Guid> season = await SeasonGuard.ResolveAsync(db, command.KitchenId, null, ct);
            if (season.IsFailure)
            {
                return season.Error;
            }

            seasonId = season.Value;
        }

        EnumInput.TryParseDefined(command.Reason, out MaterialWriteOffReason reason);
        Result<MaterialWriteOff> wo = MaterialWriteOff.Create(
            await DocumentNumbering.NextAsync(db, "kmw_number_seq", "KMW", 6, ct), command.KitchenId, seasonId, command.LineId, reason, command.Notes);
        if (wo.IsFailure)
        {
            return wo.Error;
        }

        db.MaterialWriteOffs.Add(wo.Value!);
        foreach (MaterialQtyInput l in command.Lines.GroupBy(l => l.ItemId).Select(g => new MaterialQtyInput(g.Key, g.Sum(x => x.Qty))))
        {
            Result<MaterialWriteOffLine> row = MaterialWriteOffLine.Create(wo.Value!.Id, l.ItemId, l.Qty);
            if (row.IsFailure)
            {
                return row.Error;
            }

            db.MaterialWriteOffLines.Add(row.Value!);
        }

        await db.SaveChangesAsync(ct);
        return wo.Value!.Id;
    }
}

internal sealed class CancelMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CancelMaterialWriteOffCommand>
{
    public async Task<Result> HandleAsync(CancelMaterialWriteOffCommand command, CancellationToken ct = default)
    {
        MaterialWriteOff? wo = await db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (wo is null)
        {
            return MaterialWriteOffErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, wo.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result cancelled = wo.Cancel();
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetMaterialWriteOffsValidator : AbstractValidator<GetMaterialWriteOffsQuery>
{
    public GetMaterialWriteOffsValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out DocumentStatus _)).WithMessage("الحالة غير صالحة.");
}

internal sealed class GetMaterialWriteOffsHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetMaterialWriteOffsQuery, IReadOnlyList<MaterialWriteOffSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialWriteOffSummary>>> HandleAsync(GetMaterialWriteOffsQuery query, CancellationToken ct = default)
    {
        IQueryable<MaterialWriteOff> rows = db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            rows = rows.Where(r => r.KitchenId == k);
        }

        if (query.LineId is { } l)
        {
            rows = rows.Where(r => r.LineId == l);
        }

        if (EnumInput.TryParseDefined(query.Status, out DocumentStatus status))
        {
            rows = rows.Where(r => r.Status == status);
        }

        bool cost = CostVisibility.Visible(currentUser);
        return Result.Success<IReadOnlyList<MaterialWriteOffSummary>>([.. (await MaterialReads.WriteOffsAsync(db, kitchenContext, stock, rows.OrderByDescending(r => r.CreatedAtUtc).Take(500), ct)).Select(w => CostVisibility.Redact(w, cost))]);
    }
}

internal sealed class GetMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetMaterialWriteOffQuery, MaterialWriteOffSummary>
{
    public async Task<Result<MaterialWriteOffSummary>> HandleAsync(GetMaterialWriteOffQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<MaterialWriteOffSummary> rows = await MaterialReads.WriteOffsAsync(db, kitchenContext, stock, db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext).Where(w => w.Id == query.Id), ct);
        return rows.Count == 0 ? MaterialWriteOffErrors.NotFound : CostVisibility.Redact(rows[0], CostVisibility.Visible(currentUser));
    }
}
