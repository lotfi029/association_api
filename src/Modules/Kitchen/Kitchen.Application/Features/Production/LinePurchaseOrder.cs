using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// D8: «أمر شراء» from one or more approved lines (waiting for materials or ready). Each line buys its own
/// <see cref="LineItemPlan.ToBuy"/> (<see cref="LineMaterialsPlanner"/>, which already subtracts what is on its way).
/// <list type="bullet">
/// <item>KL-A6 destination: the lines' own warehouse (one of «مخازن المطبخ», Q11). The chosen lines must share it, and a given
/// destination must be it (409 <c>Supply.PurchaseWarehouseMismatch</c>): received goods are attributed to the line in its warehouse.</item>
/// <item>Fund: the given one, else the first line's fund.</item>
/// <item>Supplier: the given one, else «الجمعية» (<see cref="SystemSuppliers.Association"/>). Finance approves the PO.</item>
/// <item>One purchase-only material request (<c>KMR_</c>, Submitted, source = the destination) per line links it to the PO.</item>
/// <item>KL-A3: the caller may send its own items (any unit, optional price), notes, and send the PO to finance at once; else it
/// stays a kitchen draft (editable on the PO screens) until «إرسال للاعتماد».</item>
/// </list>
/// Lock order: the request key, the readiness lock, then the writes.
/// </summary>
internal sealed class CreateLinePurchaseOrderValidator : AbstractValidator<CreateLinePurchaseOrderCommand>
{
    public CreateLinePurchaseOrderValidator()
    {
        RuleFor(c => c.Notes).MaximumLength(500).WithMessage("الملاحظات 500 حرف على الأكثر.");
        RuleFor(c => c.Items).Must(i => i is null || i.Count <= 200).WithMessage("200 صنف على الأكثر في أمر الشراء.");
    }
}

internal sealed class CreateLinePurchaseOrderHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders,
    ISupplierDirectory suppliers, IUnitCostEstimator estimator, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateLinePurchaseOrderCommand, RequestPurchaseResult>
{
    public Task<Result<RequestPurchaseResult>> HandleAsync(CreateLinePurchaseOrderCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.LinePurchaseOrder, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            null, ct);

    private async Task<Result<RequestPurchaseResult>> SaveAsync(CreateLinePurchaseOrderCommand command, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        if (command.LineIds.Count == 0)
        {
            return SupplyErrors.LineNotPurchasable;
        }

        List<Guid> ids = [.. command.LineIds.Distinct()];
        List<ProductionLine> lines = await db.ProductionLines
            .Where(l => ids.Contains(l.Id) && l.ApprovedAtUtc != null).OrderBy(l => l.Number).ToListAsync(ct);
        if (lines.Count != ids.Count
            || lines.Any(l => LineStatusView.Display(l.Status) is not (ProductionLineStatus.AwaitingMaterials or ProductionLineStatus.Ready)))
        {
            return SupplyErrors.LineNotPurchasable;
        }

        Guid supplierId = command.SupplierId ?? SystemSuppliers.Association;
        SupplierRef? supplier = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (supplier is not { IsActive: true })
        {
            return SupplyErrors.SupplierInvalid;
        }

        if (lines[0].WarehouseId is not { } destination || lines.Any(l => l.WarehouseId != destination)
            || command.DestinationWarehouseId is { } chosen && chosen != destination)
        {
            return SupplyErrors.PurchaseWarehouseMismatch;
        }

        Guid? fundId = command.FundId ?? lines[0].FundId;

        List<(ProductionLine Line, Guid ItemId, decimal Qty)> buys = [];
        Dictionary<Guid, decimal> givenPrices = [];
        if (command.Items is { Count: > 0 } given)
        {
            // KL-A3: the kitchen chose the items itself - converted to each item's stock unit (a price per stock unit = price ÷ factor).
            var refs = (await stock.GetItemsAsync([.. given.Select(i => i.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId);
            foreach (LinePurchaseItem item in given)
            {
                if (item.Quantity <= 0 || item.UnitPrice is < 0 || !refs.TryGetValue(item.ItemId, out KitchenItemRef? itemRef) || !itemRef.IsActive || itemRef.IsTemplate)
                {
                    return SupplyErrors.PurchaseItemInvalid;
                }

                ProductionLine? forLine = item.LineId is { } lineId ? lines.FirstOrDefault(l => l.Id == lineId) : lines[0];
                if (forLine is null)
                {
                    return SupplyErrors.PurchaseItemLineInvalid;
                }

                decimal factor = 1m;
                if (item.UomId is { } uomId && uomId != itemRef.StockUomId)
                {
                    if (await stock.GetConversionFactorAsync(item.ItemId, uomId, ct) is not { } f || f <= 0)
                    {
                        return SupplyErrors.PurchaseItemInvalid;
                    }

                    factor = f;
                }

                // KLF M3: the whole-number rule applies to the quantity in the stock unit (what the PO and the receipt carry).
                decimal stockQty = decimal.Round(item.Quantity * factor, 3);
                if (!itemRef.AllowsFractions && stockQty != decimal.Truncate(stockQty))
                {
                    return SupplyErrors.PurchaseItemNotWhole;
                }

                buys.Add((forLine, item.ItemId, stockQty));
                if (item.UnitPrice is > 0 and { } price)
                {
                    // KLF M3: the same item twice is merged into one PO line, so it can carry only one price per stock unit.
                    decimal perStock = decimal.Round(price / factor, 6);
                    if (givenPrices.TryGetValue(item.ItemId, out decimal earlier) && earlier != perStock)
                    {
                        return SupplyErrors.PurchaseItemPriceConflict;
                    }

                    givenPrices[item.ItemId] = perStock;
                }
            }
        }

        foreach (ProductionLine line in command.Items is { Count: > 0 } ? [] : lines)
        {
            Result<IReadOnlyList<LineItemPlan>> plan = await LineMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, line, ct);
            if (plan.IsFailure)
            {
                return plan.Error;
            }

            buys.AddRange(plan.Value!.Where(p => p.ToBuy > 0).Select(p => (line, p.ItemId, decimal.Round(p.ToBuy, 3))));
        }

        buys = [.. buys.Where(b => b.Qty > 0)];
        if (buys.Count == 0)
        {
            return SupplyErrors.NothingToBuy;
        }

        Guid poId;
        bool append = command.PurchaseOrderId is not null;
        if (command.PurchaseOrderId is { } existingId)
        {
            PurchaseOrderRef? po = (await purchaseOrders.GetAsync([existingId], ct)).FirstOrDefault();
            if (po is null || po.Status != "Draft" || po.WarehouseId != destination)
            {
                return SupplyErrors.PurchaseOrderNotDraft;
            }

            poId = existingId;
        }
        else
        {
            poId = Guid.CreateVersion7();
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        DateOnly earliest = lines.Select(l => l.PlannedDate).Min();
        DateOnly delivery = command.RequestedDeliveryDate ?? (earliest > today ? earliest.AddDays(-1) : today.AddDays(1));
        if (delivery < today)
        {
            delivery = today;
        }

        foreach (IGrouping<Guid, (ProductionLine Line, Guid ItemId, decimal Qty)> forLine in buys.GroupBy(b => b.Line.Id))
        {
            ProductionLine line = forLine.First().Line;
            string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
            Result<MaterialRequest> created = MaterialRequest.Create(number, line.Id, null, destination, line.PlannedDate, $"شراء لبند الإنتاج {line.Number}");
            if (created.IsFailure)
            {
                return created.Error;
            }

            MaterialRequest kmr = created.Value!;
            db.MaterialRequests.Add(kmr);
            foreach (IGrouping<Guid, (ProductionLine Line, Guid ItemId, decimal Qty)> item in forLine.GroupBy(b => b.ItemId))
            {
                Result<MaterialRequestLine> row = MaterialRequestLine.Create(kmr.Id, item.Key, 0, item.Sum(b => b.Qty));
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.MaterialRequestLines.Add(row.Value!);
            }

            Result submitted = kmr.Submit(null, null, now);
            if (submitted.IsFailure)
            {
                return submitted.Error;
            }

            kmr.AttachPurchase(poId, delivery);
            if (line.EstReadyDate is null || line.EstReadyDate < delivery)
            {
                line.SetEstReadyDate(delivery);
            }
        }

        List<Guid> itemIds = [.. buys.Select(b => b.ItemId).Distinct()];
        Dictionary<Guid, (decimal? Price, string Source)> prices = await LineMaterialsPlanner.PricesAsync(stock, estimator, destination, itemIds, ct);
        // The order names its line only when it buys for one; for several, each line's material request links it to the order
        // and the notes name the lines.
        List<ProductionLine> served = [.. lines.Where(l => buys.Exists(b => b.Line.Id == l.Id))];
        ProductionLine? single = served.Count == 1 ? served[0] : null;
        string? notes = !string.IsNullOrWhiteSpace(command.Notes) ? command.Notes.Trim() : single is null ? NotesFor(served) : null;
        db.Outbox().Enqueue(new KitchenPurchaseRequested(
            Guid.CreateVersion7(), time.GetUtcNow(), poId, Guid.Empty, destination, "KitchenLine", null, null, null, null,
            [.. itemIds.Select(i => new KitchenPurchaseRequestedLine(i, buys.Where(b => b.ItemId == i).Sum(b => b.Qty),
                givenPrices.TryGetValue(i, out decimal given) ? given : prices.GetValueOrDefault(i).Price is > 0 and var p ? p : null))],
            single?.Id, single?.Number, null, delivery, null, null, supplierId, append ? true : null,
            Guid.TryParse(currentUser.UserId, out Guid me) ? me : null, fundId,
            notes, command.SendForApproval ? true : null));
        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);

        return new RequestPurchaseResult(poId, append, delivery,
            [.. buys.GroupBy(b => (b.Line.Id, b.Line.Number, b.ItemId)).Select(g => new RequestPurchaseLine(g.Key.Id, g.Key.Number, g.Key.ItemId, g.Sum(b => b.Qty)))],
            destination, fundId);
    }

    /// <summary>The default notes of an order for several lines: their numbers (the first 20, so it fits the 500 characters).</summary>
    private static string NotesFor(List<ProductionLine> lines) =>
        $"شراء مطبخ للبنود {string.Join("، ", lines.Take(20).Select(l => l.Number))}{(lines.Count > 20 ? " وغيرها" : "")}";
}
