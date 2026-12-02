using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Lines;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Runs;

internal sealed class FinishProductionLineValidator : AbstractValidator<FinishProductionLineCommand>
{
    public FinishProductionLineValidator()
    {
        RuleFor(c => c.Servings).InclusiveBetween(1, 1_000_000).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleForEach(c => c.Ingredients).ChildRules(i =>
        {
            i.RuleFor(x => x.Consumed).GreaterThanOrEqualTo(0).WithMessage("الكمية المستهلكة لا تكون سالبة.")
                .PrecisionScale(18, 3, true).WithMessage("الكمية بثلاثة أرقام عشرية على الأكثر.");
            i.RuleFor(x => x.Wasted).GreaterThanOrEqualTo(0).WithMessage("الهالك لا يكون سالبًا.")
                .PrecisionScale(18, 3, true).WithMessage("الكمية بثلاثة أرقام عشرية على الأكثر.");
            i.RuleFor(x => x.VarianceReason).MaximumLength(500);
        });
    }
}

/// <summary>
/// KPW (2026-12-02) «تم الإنتاج», built on KV2-K7's run confirm (BRD PR-1..PR-7): one transaction - kitchen row → readiness lock →
/// the line in production → no pending extra (EX-5) → servings ≤ max producible, variance reasons → <c>LineStock.TakeAsync</c> (SI
/// consumption + SA waste through Inventory, retained first then shared) → one run → one meal batch (<c>KMB_</c>) → cost → the line
/// is Produced (fewer servings than planned are accepted - «أقل من المطلوب») and its card frozen → readiness for the kitchen. What
/// the line still holds stays held until «إرجاع للمخزن» (owner decision 1: nothing moves automatically).
/// </summary>
internal sealed class FinishProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<FinishProductionLineCommand, ProductionLineSummary>
{
    public async Task<Result<ProductionLineSummary>> HandleAsync(FinishProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        if (!line.CanFinish)
        {
            return line.IsOpen ? LineErrors.NotInProduction : LineErrors.NotOpen;
        }

        if (await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AnyAsync(x => x.ProductionLineId == line.Id && x.Status == ExtraStatus.PendingApproval, ct))
        {
            return LineErrors.ExtrasPending;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<RunRules.Need> needs = await RunRules.NeedsAsync(db, line, ct);
        Dictionary<Guid, (decimal Retained, decimal Shared)> available = await LineStock.AvailableAsync(db, stock, line.KitchenId, store.WarehouseId, line.Id, ct);
        int max = RunRules.MaxProducible(needs, available);
        var given = (command.Ingredients ?? []).GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g => g.Last());
        // KV2-RV (21): the servings are bounded by the line's materials whether or not actual quantities are given - entering a
        // smaller consumption never makes more servings out of stock the line doesn't hold.
        if (command.Servings > max)
        {
            return RunErrors.ExceedsMaxProducible with { Args = [max.ToString(System.Globalization.CultureInfo.InvariantCulture)] };
        }

        List<LineTake> takes = [];
        Dictionary<Guid, (decimal Planned, string? Reason)> plannedByItem = [];
        foreach (RunRules.Need n in needs)
        {
            decimal planned = RunRules.Planned(n, command.Servings);
            RunIngredientInput? input = given.GetValueOrDefault(n.ItemId);
            decimal consumed = input?.Consumed ?? planned;
            decimal wasted = input?.Wasted ?? 0;
            if (planned > 0 && Math.Abs(consumed - planned) > planned * RunRules.VariancePercent / 100m && string.IsNullOrWhiteSpace(input?.VarianceReason))
            {
                return RunErrors.VarianceReasonRequired;
            }

            plannedByItem[n.ItemId] = (planned, input?.VarianceReason);
            if (consumed + wasted > 0)
            {
                takes.Add(new LineTake(n.ItemId, consumed, wasted));
            }
        }

        if (!Guid.TryParse(currentUser.UserId, out Guid employee))
        {
            return DomainErrors.IdRequired;
        }

        // The run spans «إنتاج» → «تم الإنتاج».
        DateTime startAt = line.FirstRunAtUtc is { } first && first < now ? first : now.AddSeconds(-1);
        Result<ProductionRun> created = ProductionRun.Create(
            await DocumentNumbering.NextAsync(db, "krn_number_seq", "KRN", 6, ct), line, OrganizationCalendar.ToLocalDate(now), startAt, now, command.Servings,
            employee, command.Notes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProductionRun run = created.Value!;
        Result<LineTakeResult> taken = await LineStock.TakeAsync(
            db, stock, line.KitchenId, store.WarehouseId, line, takes, "هالك تشغيل إنتاج",
            new Inventory.Contracts.Kitchen.KitchenDocRef(line.KitchenId, line.SeasonId, line.RequestId, line.Id, "KitchenRun", run.Id, run.Number),
            nameof(ProductionRun), run.Id, now, ct);
        if (taken.IsFailure)
        {
            return taken.Error;
        }

        HashSet<Guid> overhead = [.. needs.Where(n => n.Overhead).Select(n => n.ItemId)];
        decimal cost = decimal.Round(taken.Value!.ConsumedValue.Where(kv => !overhead.Contains(kv.Key)).Sum(kv => kv.Value), 2);
        decimal wasteCost = decimal.Round(taken.Value.WasteValue.Values.Sum(), 2);
        run.SetPosting(taken.Value.Issue?.DocumentId, taken.Value.Issue?.Number, taken.Value.Waste?.DocumentId, taken.Value.Waste?.Number, cost, wasteCost);
        db.ProductionRuns.Add(run);
        foreach (LineTake t in takes)
        {
            (decimal planned, string? reason) = plannedByItem[t.ItemId];
            ProductionRunLine row = ProductionRunLine.Create(run.Id, t.ItemId, planned, t.Consumed, t.Wasted, reason).Value!;
            row.SetRate(taken.Value.Rates.GetValueOrDefault(t.ItemId));
            row.SetFromShared(taken.Value.FromShared.GetValueOrDefault(t.ItemId));
            db.ProductionRunLines.Add(row);
        }

        Meal meal = await db.Meals.FirstAsync(m => m.Id == line.MealId, ct);
        Result<MealBatch> batch = MealBatch.Create(
            await DocumentNumbering.NextAsync(db, "kmb_number_seq", "KMB", 6, ct), line.KitchenId, line.SeasonId, line.MealId, run.Id, line.Id, line.RequestId,
            line.SponsorSupplierId, now, now.AddHours(meal.ShelfLifeHours), command.Servings, cost / command.Servings);
        if (batch.IsFailure)
        {
            return batch.Error;
        }

        db.MealBatches.Add(batch.Value!);
        run.SetBatch(batch.Value!.Id);
        MealLedgerWriter.Record(db, batch.Value!.Id, command.Servings, MealTransactionType.Produced, now, nameof(ProductionRun), run.Id, employee)
            .SetLine(line.Id);

        line.RunConfirmed(command.Servings, now);
        line.MarkProduced(now, bySystem: false);
        await LineClosing.FreezeAsync(db, kitchenContext, stock, purchaseOrders, line, now, ct);

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.Where(l => l.Id == line.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}
