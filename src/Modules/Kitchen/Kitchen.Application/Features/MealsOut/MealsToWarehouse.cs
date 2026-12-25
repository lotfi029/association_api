using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.MealsOut;

/// <summary>
/// Production rework (D10, «نقل إلى مخزن» / «إرجاع للمطبخ»): ready servings of one production line move into a warehouse as inventory
/// stock of the meal's own item (unit «حصة», created on first use and kept on <see cref="Meal.StockItemId"/>), valued at the line's
/// cost per serving; a return takes them back into the line's batches. Each move is one stock adjustment through
/// <see cref="IKitchenStockPosting"/> (the one kitchen → inventory write path, ADR-KV2-1) in the same transaction as the batch change.
/// MB-8 becomes produced = distributed + wasted + remaining + in warehouse.
/// </summary>
internal static class MealStockMoves
{
    public const string MoveSource = "MealsToWarehouse";
    public const string ReturnSource = "MealsFromWarehouse";

    public static async Task<List<MealBatch>> LockLineBatchesAsync(KitchenDbContext db, Guid lineId, bool inWarehouse, CancellationToken ct)
    {
        Guid[] ids = [.. await db.MealBatches
            .Where(b => b.ProductionLineId == lineId && (inWarehouse ? b.InWarehouseQty > 0 : b.RemainingQty > 0)).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync(ct)];
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM kit.\"MealBatches\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", ct);
        List<MealBatch> batches = await db.MealBatches.Where(b => ids.Contains(b.Id)).ToListAsync(ct);
        foreach (MealBatch b in batches)
        {
            await db.Entry(b).ReloadAsync(ct);
        }

        return [.. batches.OrderBy(b => b.UseByUtc).ThenBy(b => b.ProducedAtUtc).ThenBy(b => b.Id)];
    }
}

internal sealed class MoveMealsToWarehouseValidator : AbstractValidator<MoveMealsToWarehouseCommand>
{
    public MoveMealsToWarehouseValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty().WithMessage("اختر المخزن.");
        RuleFor(c => c.Quantity).InclusiveBetween(1, 1_000_000).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class ReturnMealsToKitchenValidator : AbstractValidator<ReturnMealsToKitchenCommand>
{
    public ReturnMealsToKitchenValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty().WithMessage("اختر المخزن.");
        RuleFor(c => c.Quantity).InclusiveBetween(1, 1_000_000).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>In-date servings only, earliest use-by first; the rate is the moved servings' weighted cost per serving (materials + the
/// line's other costs), none when any batch has no cost yet.</summary>
internal sealed class MoveMealsToWarehouseHandler(
    KitchenDbContext db, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<MoveMealsToWarehouseCommand, MealStockMove>
{
    public Task<Result<MealStockMove>> HandleAsync(MoveMealsToWarehouseCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.MealsToWarehouse, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            a => CostVisibility.Redact(a, CostVisibility.Visible(currentUser)), ct);

    private async Task<Result<MealStockMove>> SaveAsync(MoveMealsToWarehouseCommand command, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return MealWasteErrors.LineNotFound;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        List<MealBatch> batches = [.. (await MealStockMoves.LockLineBatchesAsync(db, line.Id, inWarehouse: false, ct)).Where(b => !b.IsExpired(now))];
        if (batches.Sum(b => b.RemainingQty) < command.Quantity)
        {
            return MealWasteErrors.MoveInsufficient;
        }

        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == line.MealId, ct);
        if (meal is null)
        {
            return MealErrors.NotFound;
        }

        decimal other = (await LineOtherCosts.PerProducedServingAsync(db, [line.Id], ct)).GetValueOrDefault(line.Id);
        List<(MealBatch Batch, int Qty)> takes = [];
        int left = command.Quantity;
        foreach (MealBatch b in batches)
        {
            if (left == 0)
            {
                break;
            }

            int take = Math.Min(left, b.RemainingQty);
            takes.Add((b, take));
            left -= take;
        }

        decimal? rate = takes.All(t => t.Batch.UnitCost is not null)
            ? decimal.Round(takes.Sum(t => t.Qty * LineOtherCosts.BatchUnitCost(t.Batch.UnitCost, other)!.Value) / command.Quantity, 6)
            : null;
        Guid itemId = await stock.EnsureMealItemAsync(db, meal.NameAr, meal.StockItemId, ct);
        meal.SetStockItem(itemId);
        Result<KitchenPostedDoc> doc = await stock.PostMealsInAsync(
            db, command.WarehouseId, itemId, command.Quantity, rate, new KitchenDocRef(line.Id, MealStockMoves.MoveSource, Guid.CreateVersion7(), line.Number), ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        Guid? employee = MealOutReads.Employee(currentUser);
        foreach ((MealBatch b, int qty) in takes)
        {
            b.MoveToWarehouse(qty);
            MealLedgerWriter.Record(db, b.Id, -qty, MealTransactionType.MovedToWarehouse, now, MealStockMoves.MoveSource, doc.Value!.DocumentId, employee)
                .SetLine(line.Id);
        }

        await db.SaveChangesAsync(ct);
        return new MealStockMove(line.Id, itemId, command.WarehouseId, command.Quantity, doc.Value!.DocumentId, doc.Value.Number, rate);
    }
}

/// <summary>Servings come back from a warehouse into the line's batches (those holding servings in warehouses, earliest use-by first).
/// The warehouse must hold the meal item (the inventory check refuses a short warehouse).</summary>
internal sealed class ReturnMealsToKitchenHandler(
    KitchenDbContext db, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<ReturnMealsToKitchenCommand, MealStockMove>
{
    public Task<Result<MealStockMove>> HandleAsync(ReturnMealsToKitchenCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.MealsFromWarehouse, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            a => CostVisibility.Redact(a, CostVisibility.Visible(currentUser)), ct);

    private async Task<Result<MealStockMove>> SaveAsync(ReturnMealsToKitchenCommand command, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return MealWasteErrors.LineNotFound;
        }

        List<MealBatch> batches = await MealStockMoves.LockLineBatchesAsync(db, line.Id, inWarehouse: true, ct);
        Meal? meal = await db.Meals.AsNoTracking().FirstOrDefaultAsync(m => m.Id == line.MealId, ct);
        if (batches.Sum(b => b.InWarehouseQty) < command.Quantity || meal?.StockItemId is not { } itemId)
        {
            return MealWasteErrors.ReturnExceedsMoved;
        }

        Result<KitchenPostedDoc> doc = await stock.PostMealsOutAsync(
            db, command.WarehouseId, itemId, command.Quantity, new KitchenDocRef(line.Id, MealStockMoves.ReturnSource, Guid.CreateVersion7(), line.Number), ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        Guid? employee = MealOutReads.Employee(currentUser);
        int left = command.Quantity;
        foreach (MealBatch b in batches)
        {
            if (left == 0)
            {
                break;
            }

            int take = Math.Min(left, b.InWarehouseQty);
            b.ReturnFromWarehouse(take);
            MealLedgerWriter.Record(db, b.Id, take, MealTransactionType.ReturnedFromWarehouse, now, MealStockMoves.ReturnSource, doc.Value!.DocumentId, employee)
                .SetLine(line.Id);
            left -= take;
        }

        await db.SaveChangesAsync(ct);
        return new MealStockMove(line.Id, itemId, command.WarehouseId, command.Quantity, doc.Value!.DocumentId, doc.Value.Number, null);
    }
}
