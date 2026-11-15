using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Lines;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Materials;

internal sealed class CreateKitchenReturnValidator : AbstractValidator<CreateKitchenReturnCommand>
{
    public CreateKitchenReturnValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.TargetWarehouseId).NotEmpty().WithMessage("اختر المخزن المرتجع إليه.");
        RuleFor(c => c.Reason).MaximumLength(500);
        RuleFor(c => c.Lines).NotEmpty().WithMessage("المرتجع لا يحتوي على أصناف.").Must(l => l.Count <= 200);
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.Qty).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .LessThanOrEqualTo(1_000_000_000m).PrecisionScale(18, 3, true).WithMessage("الكمية بثلاثة أرقام عشرية على الأكثر."));
    }
}

/// <summary>
/// KV2-K7 (BRD KM-2, KM-3, D6): a return to a main warehouse by V3 transfer, created and confirmed in one step (<c>KRT_</c>).
/// (a) with a line: no more than the line retains (409 <c>Return.ExceedsLineBalance</c>) - <c>Returned</c> movements lower the line's
/// net issued, never its cost (R6); (b) general: no more than the store's shared stock (409 <c>Return.ExceedsShared</c>).
/// Lock order: kitchen row → readiness lock → the contract's writes.
/// </summary>
internal sealed class CreateKitchenReturnHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<CreateKitchenReturnCommand, KitchenReturnSummary>
{
    public async Task<Result<KitchenReturnSummary>> HandleAsync(CreateKitchenReturnCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, command.KitchenId, ct);
        ProductionLine? line = null;
        if (command.LineId is { } lineId)
        {
            line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == lineId && l.KitchenId == command.KitchenId, ct);
            if (line is null)
            {
                return LineErrors.NotFound;
            }
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(command.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<MaterialQtyInput> lines = [.. command.Lines.GroupBy(l => l.ItemId).Select(g => new MaterialQtyInput(g.Key, g.Sum(l => l.Qty)))];
        Dictionary<Guid, (decimal Retained, decimal Shared)> available = await LineStock.AvailableAsync(db, stock, command.KitchenId, store.WarehouseId, line?.Id, ct);
        var names = (await stock.GetItemsAsync([.. lines.Select(l => l.ItemId)], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        foreach (MaterialQtyInput l in lines)
        {
            (decimal retained, decimal shared) = available.GetValueOrDefault(l.ItemId);
            if (line is not null && l.Qty > retained)
            {
                return KitchenReturnErrors.ExceedsLineBalance with { Args = [names.GetValueOrDefault(l.ItemId, "?"), LineStock.Fmt(retained)] };
            }

            if (line is null && l.Qty > shared)
            {
                return KitchenReturnErrors.ExceedsShared with { Args = [names.GetValueOrDefault(l.ItemId, "?"), LineStock.Fmt(shared)] };
            }
        }

        Guid seasonId;
        if (line is not null)
        {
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

        Result<KitchenReturn> ret = await LineClosing.ReturnAsync(
            db, stock, store.WarehouseId, command.KitchenId, seasonId, line, command.TargetWarehouseId, command.Reason, lines,
            Guid.TryParse(currentUser.UserId, out Guid e) ? e : null, time.GetUtcNow().UtcDateTime, ct);
        if (ret.IsFailure)
        {
            return ret.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, command.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await MaterialReads.ReturnsAsync(db, kitchenContext, stock, db.KitchenReturns.Where(r => r.Id == ret.Value!.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}
