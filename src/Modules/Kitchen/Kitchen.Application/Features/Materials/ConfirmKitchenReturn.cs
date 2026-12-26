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
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Materials;

internal sealed class CreateKitchenReturnValidator : AbstractValidator<CreateKitchenReturnCommand>
{
    public CreateKitchenReturnValidator()
    {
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
/// Lock order: the request key → readiness lock → the contract's writes.
/// </summary>
internal sealed class CreateKitchenReturnHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<CreateKitchenReturnCommand, KitchenReturnSummary>
{
    public Task<Result<KitchenReturnSummary>> HandleAsync(CreateKitchenReturnCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.KitchenReturn, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            a => CostVisibility.Redact(a, CostVisibility.Visible(currentUser)), ct);

    private async Task<Result<KitchenReturnSummary>> SaveAsync(CreateKitchenReturnCommand command, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = null;
        if (command.LineId is { } lineId)
        {
            line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
            if (line is null)
            {
                return LineErrors.NotFound;
            }
        }

        // A line's materials live in its own warehouse; a general return uses the default kitchen warehouse (A6).
        Guid? warehouseId = line?.WarehouseId ?? await KitchenWarehouseList.DefaultAsync(db, ct);
        if (warehouseId is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<MaterialQtyInput> lines = [.. command.Lines.GroupBy(l => l.ItemId).Select(g => new MaterialQtyInput(g.Key, g.Sum(l => l.Qty)))];
        Dictionary<Guid, (decimal Retained, decimal Shared)> available = await LineStock.AvailableAsync(db, stock, warehouseId.Value, line?.Id, ct);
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

        Result<KitchenReturn> ret = await LineClosing.ReturnAsync(
            db, stock, warehouseId.Value, line, command.TargetWarehouseId, command.Reason, lines,
            Guid.TryParse(currentUser.UserId, out Guid e) ? e : null, time.GetUtcNow().UtcDateTime, ct);
        if (ret.IsFailure)
        {
            return ret.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);
        return (await MaterialReads.ReturnsAsync(db, stock, db.KitchenReturns.Where(r => r.Id == ret.Value!.Id), ct))[0];
    }
}
