using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Application.Features.Products;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Purchasing;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Purchasing;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Items;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Purchasing;

// KS-A2 (P8): purchase orders - quantities only (D4). Reads are gated Inventory.PurchaseOrders.View, writes .Manage
// (INV3 C3: no Kitchen.Store.* alternative); the warehouse scope guard does the real restriction.

internal static class PurchaseOrderReads
{
    /// <summary>The orders the caller may see: those of their warehouses. KL-A3 / PO-6S: the kitchen also sees what it raised and
    /// its warehouses' orders.</summary>
    public static IQueryable<PurchaseOrder> Seen(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IReadOnlyList<Guid> kitchenIds)
    {
        IQueryable<PurchaseOrder> scoped = db.PurchaseOrders.ApplyWarehouseScope(warehouseContext);
        return KitchenPurchaseOrderAccess.KitchenSees(currentUser)
            ? scoped.Union(db.PurchaseOrders.Where(p => p.Source != PurchaseOrderSource.Manual || kitchenIds.Contains(p.WarehouseId)))
            : scoped;
    }

    public static async Task<Dictionary<Guid, string>> SupplierNamesAsync(ISupplierDirectory suppliers, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] distinct = [.. ids.Where(i => i is not null).Select(i => i!.Value).Distinct()];
        return distinct.Length == 0 ? [] : (await suppliers.GetAsync(distinct, ct)).ToDictionary(s => s.Id, s => s.NameAr);
    }

    /// <summary>PNK D13: active, and its type allowed by the purchase-order rule.</summary>
    public static async Task<Error?> SupplierProblemAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        IReadOnlyList<SupplierRef> found = await suppliers.GetAsync([supplierId], ct);
        if (found.Count == 0 || !found[0].IsActive)
        {
            return PurchaseOrderErrors.SupplierNotFound;
        }

        return found[0].Allows(SupplierFeatures.PurchaseOrderSupplier)
            ? null
            : PurchaseOrderErrors.SupplierTypeNotAllowed(SupplierFeatures.NameAr(SupplierFeatures.PurchaseOrderSupplier));
    }
}

internal sealed class GetPurchaseOrdersValidator : AbstractValidator<GetPurchaseOrdersQuery>
{
    public GetPurchaseOrdersValidator()
    {
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<PurchaseOrderStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("حالة أمر الشراء غير صالحة.");
        RuleFor(q => q.Source).Must(s => EnumInput.TryParseDefined<PurchaseOrderSource>(s, out _)).When(q => q.Source is not null)
            .WithMessage("مصدر أمر الشراء غير صالح.");
        RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("بداية الفترة بعد نهايتها.");
    }
}

internal sealed class GetPurchaseOrdersHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses,
    TimeProvider timeProvider)
    : IQueryHandler<GetPurchaseOrdersQuery, IReadOnlyList<PurchaseOrderSummary>>
{
    public async Task<Result<IReadOnlyList<PurchaseOrderSummary>>> HandleAsync(GetPurchaseOrdersQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> kitchenIds = await kitchenWarehouses.GetIdsAsync(ct); // every caller: the rows' ToKitchen needs it
        IQueryable<PurchaseOrder> orders = PurchaseOrderReads.Seen(db, warehouseContext, currentUser, kitchenIds);
        orders = orders.WhereCreatedByMe(query.CreatedByMe, currentUser, p => p.CreatedByEmployeeId); // after the union, so it narrows both sides
        if (query.Kitchen is { } kitchen)
        {
            orders = kitchen
                ? orders.Where(p => p.Source != PurchaseOrderSource.Manual || kitchenIds.Contains(p.WarehouseId))
                : orders.Where(p => p.Source == PurchaseOrderSource.Manual && !kitchenIds.Contains(p.WarehouseId));
        }

        if (query.WarehouseId is { } warehouseId)
        {
            orders = orders.Where(p => p.WarehouseId == warehouseId);
        }
        else if (query.Kind is not null && WarehouseScopeExtensions.KindIds(null, query.Kind, db.Warehouses) is { } kindIds)
        {
            orders = orders.Where(p => kindIds.Contains(p.WarehouseId));
        }

        // PO-6S: "Sent" is the old name of InProgress - still accepted in a filter for one release.
        string? statusFilter = string.Equals(query.Status?.Trim(), "Sent", StringComparison.OrdinalIgnoreCase) ? "InProgress" : query.Status;
        if (statusFilter is not null && EnumInput.TryParseDefined(statusFilter, out PurchaseOrderStatus status))
        {
            orders = orders.Where(p => p.Status == status);
        }

        if (query.Source is not null && EnumInput.TryParseDefined(query.Source, out PurchaseOrderSource source))
        {
            orders = orders.Where(p => p.Source == source);
        }

        if (query.SupplierId is { } supplierId)
        {
            orders = orders.Where(p => p.SupplierId == supplierId);
        }

        if (query.AwaitingReceipt is { } awaiting)
        {
            orders = orders.Where(p => (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived) == awaiting);
        }

        if (query.From is { } from)
        {
            DateTime fromUtc = OrganizationCalendar.LocalDayStartUtc(from);
            orders = orders.Where(p => p.CreatedAtUtc >= fromUtc);
        }

        if (query.To is { } to)
        {
            DateTime toUtc = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
            orders = orders.Where(p => p.CreatedAtUtc < toUtc);
        }

        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            // Every supplier the text names (a few hundred at most): a cut list would hide orders without saying so.
            IReadOnlyList<Guid> named = await suppliers.SearchIdsByNameAsync(query.Search, int.MaxValue, ct);
            orders = orders.Where(p => EF.Functions.ILike(p.Number, pattern, LikePattern.EscapeChar)
                || p.SupplierId != null && named.Contains(p.SupplierId.Value));
        }

        if (query.ItemId is { } itemId)
        {
            orders = orders.Where(p => db.PurchaseOrderLines.Any(l => l.PurchaseOrderId == p.Id
                && db.Items.Any(i => i.Id == l.ProductId && (i.Id == itemId || i.VariantOfId == itemId))));
        }

        var rows = await orders
            .OrderByDescending(p => p.Number).ThenBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                p.Number,
                p.WarehouseId,
                p.SupplierId,
                p.Source,
                p.Status,
                p.CreatedAtUtc,
                p.CreatedByEmployeeId,
                p.RequestedDeliveryDate,
                WarehouseNameAr = db.Warehouses.Where(w => w.Id == p.WarehouseId).Select(w => w.NameAr).FirstOrDefault(),
                ToKitchen = kitchenIds.Contains(p.WarehouseId) || db.Warehouses.Any(w => w.Id == p.WarehouseId && w.IsKitchenStore),
                LineCount = db.PurchaseOrderLines.Count(l => l.PurchaseOrderId == p.Id),
                Ordered = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.Quantity) ?? 0,
                Received = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.ReceivedQuantity) ?? 0,
            })
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, rows.Select(r => r.SupplierId), ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<PurchaseOrderSummary> items =
        [
            .. rows.Select(r => new PurchaseOrderSummary(
                r.Id, r.Number, r.WarehouseId, r.WarehouseNameAr, r.SupplierId,
                r.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, r.Source.ToString(), r.Status.ToString(),
                r.LineCount, r.Ordered, r.Received, r.CreatedAtUtc, r.ToKitchen, r.CreatedByEmployeeId,
                r.RequestedDeliveryDate, OrderDelivery.IsLate(r.Status, r.RequestedDeliveryDate, today))),
        ];

        return Result.Success<IReadOnlyList<PurchaseOrderSummary>>(new PagedList<PurchaseOrderSummary>(items, rows.TotalCount));
    }
}

internal sealed class GetPurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses,
    Beneficiaries.Contracts.Needs.INeedDirectory needs, IPurchaseOrderDirectory directory, IFundDirectory funds, TimeProvider timeProvider)
    : IQueryHandler<GetPurchaseOrderQuery, PurchaseOrderDetail>
{
    public async Task<Result<PurchaseOrderDetail>> HandleAsync(GetPurchaseOrderQuery query, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(p => p.Id == query.Id, ct);
        if (order is null)
        {
            return Result.Failure<PurchaseOrderDetail>(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, order.WarehouseId, ct);
        bool toKitchenWarehouse = await kitchenWarehouses.IsKitchenWarehouseAsync(order.WarehouseId, ct);
        bool financeSees = KitchenPurchaseOrderAccess.KitchenSees(currentUser) // KL-A3 / PO-6S: the kitchen sees what it raised and its warehouses' orders
            && (order.IsKitchenRaised || toKitchenWarehouse);
        if (scope.IsFailure && !financeSees)
        {
            return Result.Failure<PurchaseOrderDetail>(PurchaseOrderErrors.NotFound);
        }

        var warehouse = await db.Warehouses.Where(w => w.Id == order.WarehouseId).Select(w => new { w.NameAr, w.IsKitchenStore }).FirstAsync(ct);
        List<PurchaseOrderLineDetail> lines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == order.Id)
            .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Id)
            .Select(l => new PurchaseOrderLineDetail(
                l.Id, l.ProductId, db.Items.Where(p => p.Id == l.ProductId).Select(p => p.NameAr).FirstOrDefault(), l.Quantity, l.ReceivedQuantity, l.Notes,
                l.EstimatedUnitCost, l.UomId, l.ConversionFactor))
            .ToListAsync(ct);
        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, [order.SupplierId], ct);

        FundRef? fund = await funds.GetForPurchasesAsync(await directory.IsForKitchenAsync(order.Id, order.WarehouseId, ct), ct);
        return Result.Success(new PurchaseOrderDetail(
            order.Id, order.Number, order.WarehouseId, warehouse.NameAr, fund?.Id, order.SupplierId,
            order.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, order.Source.ToString(), order.Status.ToString(),
            order.Notes, order.CancelReason, order.CreatedAtUtc, order.SentAtUtc, lines, toKitchenWarehouse || warehouse.IsKitchenStore, order.KitchenLineId,
            order.KitchenLineId is null ? null : order.ExternalRefNumber, order.RequestedDeliveryDate, order.SentByEmployeeId,
            order.IsKitchenRaised,
            await Needs.NeedChips.ForAsync(needs, currentUser, await NeedIdsAsync(order.Id, ct), ct),
            OrderDelivery.IsLate(order.Status, order.RequestedDeliveryDate, OrganizationCalendar.Today(timeProvider))));
    }

    /// <summary>NWF N3/N5: the needs the order's lines buy for (history rows), for the «لاحتياجات: n» chip.</summary>
    private async Task<List<Guid?>> NeedIdsAsync(Guid orderId, CancellationToken ct) =>
        await db.PurchaseOrderNeeds.AsNoTracking()
            .Join(db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == orderId), n => n.PurchaseOrderLineId, l => l.Id, (n, l) => (Guid?)n.NeedId)
            .ToListAsync(ct);
}

internal sealed class CreatePurchaseOrderValidator : AbstractValidator<CreatePurchaseOrderCommand>
{
    public CreatePurchaseOrderValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>A manual purchase order (Draft, <c>PO_</c> numbering).</summary>
internal sealed class CreatePurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<CreatePurchaseOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreatePurchaseOrderCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, command.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            // PO-6S: the kitchen manages orders for its own warehouses only.
            return Result.Failure<Guid>(scope.Error.Code == WarehouseErrors.InventoryPermissionRequired.Code && currentUser.HasPermission(KitchenPermissions.Purchases.Manage)
                ? PurchaseOrderErrors.KitchenWarehouseOnly
                : scope.Error);
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return Result.Failure<Guid>(active.Error);
        }

        if (command.SupplierId is { } supplierId && await PurchaseOrderReads.SupplierProblemAsync(suppliers, supplierId, ct) is { } supplierProblem)
        {
            return Result.Failure<Guid>(supplierProblem);
        }

        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        Result<PurchaseOrder> orderResult = PurchaseOrder.Create(
            Guid.CreateVersion7(), number, command.WarehouseId, command.SupplierId, PurchaseOrderSource.Manual,
            null, null, null, command.Notes, Guid.Parse(currentUser.UserId!));
        if (orderResult.IsFailure)
        {
            return orderResult.Error;
        }

        PurchaseOrder order = orderResult.Value!;
        order.SetRequestedDeliveryDate(command.RequestedDeliveryDate);
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return Result.Success(order.Id);
    }
}

internal sealed class UpdatePurchaseOrderHeaderValidator : AbstractValidator<UpdatePurchaseOrderHeaderCommand>
{
    public UpdatePurchaseOrderHeaderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Draft only (409 <c>PurchaseOrder.NotEditable</c>) - typically to pick the supplier before
/// sending. A warehouse change is scope-checked on both warehouses.</summary>
internal sealed class UpdatePurchaseOrderHeaderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<UpdatePurchaseOrderHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdatePurchaseOrderHeaderCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockAsync(db, command.Id, ct); // KLF (M4)
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = KitchenPurchaseOrderAccess.KitchenMayEdit(currentUser, order) // KL-A3: the kitchen edits its own unsent Draft
            ? Result.Success()
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }


        // FIX-1 (A7): a PO raised by the kitchen stays on its kitchen's warehouse - the kitchen's orders wait on it there.
        if (command.WarehouseId != order.WarehouseId && order.Source != PurchaseOrderSource.Manual)
        {
            return Result.Failure(PurchaseOrderErrors.KitchenRaisedWarehouseLocked);
        }

        if (command.WarehouseId != order.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, command.WarehouseId, ct), ct);
            if (newScope.IsFailure)
            {
                return newScope;
            }

            Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
            if (active.IsFailure)
            {
                return active;
            }
        }

        if (command.SupplierId is { } supplierId && await PurchaseOrderReads.SupplierProblemAsync(suppliers, supplierId, ct) is { } supplierProblem)
        {
            return Result.Failure(supplierProblem);
        }

        order.UpdateHeader(command.WarehouseId, command.SupplierId, command.Notes);
        if (command.SetsRequestedDeliveryDate)
        {
            order.SetRequestedDeliveryDate(command.RequestedDeliveryDate);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddPurchaseOrderLineValidator : AbstractValidator<AddPurchaseOrderLineCommand>
{
    public AddPurchaseOrderLineValidator()
    {
        RuleFor(c => c.PurchaseOrderId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class AddPurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IUnitCostEstimator estimator, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<AddPurchaseOrderLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddPurchaseOrderLineCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockAsync(db, command.PurchaseOrderId, ct); // KLF (M4)
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.NotFound);
        }

        Result scope = KitchenPurchaseOrderAccess.KitchenMayEdit(currentUser, order) // KL-A3: the kitchen edits its own unsent Draft
            ? Result.Success()
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.NotEditable);
        }


        var item = await db.Items.Where(p => p.Id == command.ProductId).Select(p => new { p.Id }).FirstOrDefaultAsync(ct);
        if (item is null)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.ProductNotFound);
        }

        // INV3 (ERD §6): the line's unit (default: the stock unit) and its factor, frozen on the line.
        Result<ItemConversionData> conversions = await ItemConversions.LoadAsync(db, command.ProductId, ct);
        if (conversions.IsFailure)
        {
            return Result.Failure<Guid>(conversions.Error);
        }

        Guid uomId = command.UomId ?? conversions.Value!.StockUomId;
        Result<UomFactor> factor = conversions.Value!.Resolve(uomId);
        if (factor.IsFailure)
        {
            return Result.Failure<Guid>(factor.Error);
        }

        // RV3 (INV-F5): FR-UOM-002 on purchase-order lines - the line's own unit.
        if (!await QuantityRules.IsAllowedForUnitAsync(db, uomId, command.Quantity, ct))
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.QuantityMustBeInteger);
        }

        if (await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == order.Id && l.ProductId == command.ProductId && l.UomId == uomId, ct))
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.DuplicateProduct);
        }

        Result<PurchaseOrderLine> lineResult = PurchaseOrderLine.Create(order.Id, command.ProductId, uomId, factor.Value.Factor, command.Quantity, command.Notes);
        if (lineResult.IsFailure)
        {
            return lineResult.Error;
        }

        PurchaseOrderLine line = lineResult.Value!;

        // SE-A3 (E4): the read-only estimate, from the same helper as the kitchen's.
        line.SetEstimate((await estimator.EstimateAsync([command.ProductId], ct)).GetValueOrDefault(command.ProductId)?.UnitCost);
        db.PurchaseOrderLines.Add(line);
        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}

internal sealed class UpdatePurchaseOrderLineValidator : AbstractValidator<UpdatePurchaseOrderLineCommand>
{
    public UpdatePurchaseOrderLineValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdatePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<UpdatePurchaseOrderLineCommand>
{
    public async Task<Result> HandleAsync(UpdatePurchaseOrderLineCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockForLineAsync(db, command.LineId, ct); // KLF (M4)
        PurchaseOrderLine? line = await db.PurchaseOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(PurchaseOrderErrors.LineNotFound);
        }

        PurchaseOrder order = await db.PurchaseOrders.FirstAsync(p => p.Id == line.PurchaseOrderId, ct);
        Result scope = KitchenPurchaseOrderAccess.KitchenMayEdit(currentUser, order) // KL-A3: the kitchen edits its own unsent Draft
            ? Result.Success()
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }


        // RV3 (INV-F5): FR-UOM-002 on purchase-order lines.
        if (!await QuantityRules.IsAllowedForUnitAsync(db, line.UomId, command.Quantity, ct))
        {
            return Result.Failure(PurchaseOrderErrors.QuantityMustBeInteger);
        }

        Result updateResult = line.Update(command.Quantity, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RemovePurchaseOrderLineValidator : AbstractValidator<RemovePurchaseOrderLineCommand>
{
    public RemovePurchaseOrderLineValidator() => RuleFor(c => c.LineId).NotEmpty();
}

/// <summary>A Draft PO line is removed outright - the same BR-007 exception as a Draft receipt line
/// (nothing has been ordered or received yet).</summary>
internal sealed class RemovePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<RemovePurchaseOrderLineCommand>
{
    public async Task<Result> HandleAsync(RemovePurchaseOrderLineCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockForLineAsync(db, command.LineId, ct); // KLF (M4)
        PurchaseOrderLine? line = await db.PurchaseOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(PurchaseOrderErrors.LineNotFound);
        }

        PurchaseOrder order = await db.PurchaseOrders.FirstAsync(p => p.Id == line.PurchaseOrderId, ct);
        Result scope = KitchenPurchaseOrderAccess.KitchenMayEdit(currentUser, order) // KL-A3: the kitchen edits its own unsent Draft
            ? Result.Success()
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        // NWF N2: PurchaseOrderNeeds is insert-only and points at the line (FK RESTRICT) - refuse, never a 500.
        if (await db.PurchaseOrderNeeds.AnyAsync(n => n.PurchaseOrderLineId == line.Id, ct))
        {
            return Result.Failure(PurchaseOrderErrors.LineHasNeeds);
        }

        db.PurchaseOrderLines.Remove(line);
        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SendPurchaseOrderValidator : AbstractValidator<SendPurchaseOrderCommand>
{
    public SendPurchaseOrderValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// PO-6S: «تأكيد الأمر» - whoever may edit the order starts it in one step: <c>PurchaseOrders.Manage</c> within the
/// order's warehouse, <c>Kitchen.Purchases.Manage</c> for a kitchen warehouse, or the kitchen
/// (<c>Kitchen.MaterialRequests.Submit</c>) for a Draft it raised. Draft → InProgress. No second person is needed. With no
/// supplier the seeded «الجمعية» is put on the order; the supplier must be active; at least one line.
/// </summary>
internal sealed class SendPurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<SendPurchaseOrderCommand>
{
    public async Task<Result> HandleAsync(SendPurchaseOrderCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockAsync(db, command.Id, ct); // KLF (M4)
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result access = KitchenPurchaseOrderAccess.KitchenMayEdit(currentUser, order) // the kitchen starts what it raised
            ? Result.Success()
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (access.IsFailure)
        {
            return access;
        }

        if (order.Status is not PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        Guid supplierId = order.SupplierId ?? SystemSuppliers.Association;
        if (await PurchaseOrderReads.SupplierProblemAsync(suppliers, supplierId, ct) is { } supplierProblem)
        {
            return Result.Failure(supplierProblem);
        }

        if (!await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == order.Id, ct))
        {
            return Result.Failure(PurchaseOrderErrors.NoLines);
        }

        if (order.SupplierId is null)
        {
            order.UpdateHeader(order.WarehouseId, supplierId, order.Notes);
        }

        order.Send(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KL-A3: who may work on a Draft order. The kitchen (<c>Kitchen.MaterialRequests.Submit</c>) edits its own
/// kitchen-raised Draft, wherever it is delivered (the kitchen has no warehouse scope);
/// anyone else needs <c>PurchaseOrders.Manage</c> within the order's warehouse scope (the old rule).</summary>
internal static class KitchenPurchaseOrderAccess
{
    public static bool KitchenSees(ICurrentUser currentUser) =>
        currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit) || currentUser.HasPermission(KitchenPermissions.Purchases.Receive)
        || currentUser.HasPermission(KitchenPermissions.Purchases.Manage);

    /// <summary>PO-6S: the permission a write on this warehouse needs. A caller without <c>PurchaseOrders.Manage</c> who
    /// holds <c>Kitchen.Purchases.Manage</c> manages the orders of a kitchen warehouse («مخازن المطبخ») only.</summary>
    public static async Task<string> WritePermissionAsync(
        ICurrentUser currentUser, IKitchenWarehouseReader kitchenWarehouses, Guid warehouseId, CancellationToken ct) =>
        !currentUser.HasPermission(InventoryPermissions.PurchaseOrders.Manage)
        && currentUser.HasPermission(KitchenPermissions.Purchases.Manage)
        && await kitchenWarehouses.IsKitchenWarehouseAsync(warehouseId, ct)
            ? KitchenPermissions.Purchases.Manage
            : InventoryPermissions.PurchaseOrders.Manage;

    public static bool KitchenMayEdit(ICurrentUser currentUser, PurchaseOrder order) =>
        currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit) && order.IsKitchenRaised
        && order.Status == PurchaseOrderStatus.Draft;
}

internal sealed class CancelPurchaseOrderValidator : AbstractValidator<CancelPurchaseOrderCommand>
{
    public CancelPurchaseOrderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500).WithMessage("سبب الإلغاء مطلوب.");
    }
}

/// <summary>Draft or InProgress, with a reason. A PO with any non-cancelled receipt → 409
/// <c>PurchaseOrder.HasReceipts</c> (a PartiallyReceived PO is closed short instead - FIX-1 A1). A kitchen PO publishes
/// <c>PurchaseOrderCancelled</c> (FIX-1 A2) so the orders waiting on it go back to AwaitingMaterials.</summary>
internal sealed class CancelPurchaseOrderHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<CancelPurchaseOrderCommand>
{
    public async Task<Result> HandleAsync(CancelPurchaseOrderCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        // RV3 (INV-F13): an integrity check on this one, already-authorised PO - unscoped. Filtered by the
        // caller's VIEW scope, a caller who can operate the PO's warehouse but not view it (OperateAll without
        // ViewAllWarehouses) saw no receipts and could cancel a PO with a pending one. (The method already
        // calls EnsureWarehouseWritableAsync above, so AMS0002 needs no pragma here.)
        if (await db.StockDocuments.AnyAsync(e => e.IsActive && e.PurchaseOrderId == order.Id && e.Status != DocStatus.Cancelled, ct))
        {
            return Result.Failure(PurchaseOrderErrors.HasReceipts);
        }

        if (order.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.InProgress))
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        Result cancelResult = order.Cancel(command.Reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        if (await PurchaseOrderReceiving.IsKitchenAsync(db, order, ct))
        {
            db.Outbox().Enqueue(new PurchaseOrderCancelled(Guid.CreateVersion7(), timeProvider.GetUtcNow(), order.Id, order.WarehouseId, Guid.Empty, order.KitchenLineId));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ClosePurchaseOrderShortValidator : AbstractValidator<ClosePurchaseOrderShortCommand>
{
    public ClosePurchaseOrderShortValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(500);
    }
}

/// <summary>FIX-1 (A1): PartiallyReceived → ClosedShort («إغلاق بالكمية المستلمة»). The lines keep their received
/// quantity; <c>PurchaseOrderReceived</c> goes out with IsFullyReceived = true and ClosedShort = true, so the kitchen
/// raises the top-up for what arrived (its existing idempotency layers still apply).</summary>
internal sealed class ClosePurchaseOrderShortHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, IKitchenWarehouseReader kitchenWarehouses)
    : ICommandHandler<ClosePurchaseOrderShortCommand>
{
    public async Task<Result> HandleAsync(ClosePurchaseOrderShortCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, await KitchenPurchaseOrderAccess.WritePermissionAsync(currentUser, kitchenWarehouses, order.WarehouseId, ct), ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        // FIX-4 (M1): a Draft receipt against this PO could never be confirmed after the close - cancel it first.
        if (await db.StockDocuments.AnyAsync(e => e.IsActive && e.PurchaseOrderId == order.Id && e.Status == DocStatus.Draft, ct))
        {
            return Result.Failure(PurchaseOrderErrors.HasDraftReceipts);
        }

        Result closed = order.CloseShort(command.Reason);
        if (closed.IsFailure)
        {
            return closed;
        }

        await PurchaseOrderReceiving.PublishReceivedAsync(db, order, timeProvider.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetPurchaseOrdersPagingValidator : AbstractValidator<GetPurchaseOrdersQuery>
{
    public GetPurchaseOrdersPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
