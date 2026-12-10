using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Hr.Contracts;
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
    }
}

internal sealed class GetPurchaseOrdersHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetPurchaseOrdersQuery, IReadOnlyList<PurchaseOrderSummary>>
{
    public async Task<Result<IReadOnlyList<PurchaseOrderSummary>>> HandleAsync(GetPurchaseOrdersQuery query, CancellationToken ct = default)
    {
        IQueryable<PurchaseOrder> scoped = db.PurchaseOrders.ApplyWarehouseScope(warehouseContext);
        // KPW: the finance approver sends every order, so it sees every order (org-wide).
        IQueryable<PurchaseOrder> orders = currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove)
            ? db.PurchaseOrders
            : KitchenPurchaseOrderAccess.KitchenSees(currentUser) // KL-A3: the kitchen also sees the orders it raised
                ? scoped.Union(db.PurchaseOrders.Where(p => p.Source != PurchaseOrderSource.Manual))
                : scoped;
        if (query.WarehouseId is { } warehouseId)
        {
            orders = orders.Where(p => p.WarehouseId == warehouseId);
        }
        else if (query.Kind is not null && WarehouseScopeExtensions.KindIds(null, query.Kind, db.Warehouses) is { } kindIds)
        {
            orders = orders.Where(p => kindIds.Contains(p.WarehouseId));
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out PurchaseOrderStatus status))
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

        // KL-A3 (Q4): finance's waiting list - a manual Draft, or a kitchen Draft the kitchen has sent for approval.
        if (query.AwaitsFinance is { } awaits)
        {
            orders = awaits
                ? orders.Where(p => (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.KitchenApproved)
                    && (p.Source == PurchaseOrderSource.Manual || p.SentForApprovalAtUtc != null))
                : orders.Where(p => !((p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.KitchenApproved)
                    && (p.Source == PurchaseOrderSource.Manual || p.SentForApprovalAtUtc != null)));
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
                p.FundId,
                p.CreatedAtUtc,
                p.SentForApprovalAtUtc,
                WarehouseNameAr = db.Warehouses.Where(w => w.Id == p.WarehouseId).Select(w => w.NameAr).FirstOrDefault(),
                ToKitchen = db.Warehouses.Any(w => w.Id == p.WarehouseId && w.IsKitchenStore),
                WarehouseFundId = db.Warehouses.Where(w => w.Id == p.WarehouseId).Select(w => w.FundId).FirstOrDefault(),
                LineCount = db.PurchaseOrderLines.Count(l => l.PurchaseOrderId == p.Id),
                Ordered = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.Quantity) ?? 0,
                Received = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.ReceivedQuantity) ?? 0,
            })
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, rows.Select(r => r.SupplierId), ct);
        List<PurchaseOrderSummary> items =
        [
            .. rows.Select(r => new PurchaseOrderSummary(
                r.Id, r.Number, r.WarehouseId, r.WarehouseNameAr, r.FundId ?? r.WarehouseFundId, r.SupplierId,
                r.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, r.Source.ToString(), r.Status.ToString(),
                r.LineCount, r.Ordered, r.Received, r.CreatedAtUtc, r.ToKitchen, r.SentForApprovalAtUtc,
                r.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.KitchenApproved
                    && (r.Source == PurchaseOrderSource.Manual || r.SentForApprovalAtUtc != null))),
        ];

        return Result.Success<IReadOnlyList<PurchaseOrderSummary>>(new PagedList<PurchaseOrderSummary>(items, rows.TotalCount));
    }
}

internal sealed class GetPurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser)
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
        bool financeSees = currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove) // KPW: finance sends every order
            || order.IsKitchenRaised && KitchenPurchaseOrderAccess.KitchenSees(currentUser); // KL-A3: the kitchen sees what it raised
        if (scope.IsFailure && !financeSees)
        {
            return Result.Failure<PurchaseOrderDetail>(PurchaseOrderErrors.NotFound);
        }

        var warehouse = await db.Warehouses.Where(w => w.Id == order.WarehouseId).Select(w => new { w.NameAr, w.IsKitchenStore, w.FundId }).FirstAsync(ct);
        List<PurchaseOrderLineDetail> lines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == order.Id)
            .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Id)
            .Select(l => new PurchaseOrderLineDetail(
                l.Id, l.ProductId, db.Items.Where(p => p.Id == l.ProductId).Select(p => p.NameAr).FirstOrDefault(), l.Quantity, l.ReceivedQuantity, l.Notes,
                l.EstimatedUnitCost, l.UomId, l.ConversionFactor))
            .ToListAsync(ct);
        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, [order.SupplierId], ct);

        return Result.Success(new PurchaseOrderDetail(
            order.Id, order.Number, order.WarehouseId, warehouse.NameAr, order.FundId ?? warehouse.FundId, order.SupplierId,
            order.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, order.Source.ToString(), order.Status.ToString(),
            order.Notes, order.CancelReason, order.CreatedAtUtc, order.SentAtUtc, lines, warehouse.IsKitchenStore, order.KitchenLineId,
            order.KitchenLineId is null ? null : order.ExternalRefNumber, order.RequestedDeliveryDate, order.SentByEmployeeId,
            order.SentForApprovalAtUtc, order.SentForApprovalByEmployeeId, order.AwaitsFinance, order.IsKitchenRaised));
    }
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
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers)
    : ICommandHandler<CreatePurchaseOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreatePurchaseOrderCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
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
        // D8: the order pays from its destination's fund.
        order.SetFund(await db.Warehouses.Where(w => w.Id == command.WarehouseId).Select(w => w.FundId).FirstOrDefaultAsync(ct));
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
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers)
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
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        if (order.IsKitchenRaised && order.SentForApprovalAtUtc is not null)
        {
            return Result.Failure(PurchaseOrderErrors.SentForApproval); // KLF (M4): finance approves what was sent
        }

        // FIX-1 (A7): a PO raised by the kitchen stays on its kitchen's warehouse - the kitchen's orders wait on it there.
        if (command.WarehouseId != order.WarehouseId && order.Source != PurchaseOrderSource.Manual)
        {
            return Result.Failure(PurchaseOrderErrors.KitchenRaisedWarehouseLocked);
        }

        if (command.WarehouseId != order.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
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

        if (command.WarehouseId != order.WarehouseId)
        {
            // D8: a warehouse change takes the new destination's fund.
            order.SetFund(await db.Warehouses.Where(w => w.Id == command.WarehouseId).Select(w => w.FundId).FirstOrDefaultAsync(ct));
        }

        order.UpdateHeader(command.WarehouseId, command.SupplierId, command.Notes);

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

internal sealed class AddPurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IUnitCostEstimator estimator)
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
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.NotEditable);
        }

        if (order.IsKitchenRaised && order.SentForApprovalAtUtc is not null)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.SentForApproval); // KLF (M4)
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

internal sealed class UpdatePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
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
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        if (order.IsKitchenRaised && order.SentForApprovalAtUtc is not null)
        {
            return Result.Failure(PurchaseOrderErrors.SentForApproval); // KLF (M4): finance approves what was sent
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
internal sealed class RemovePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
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
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        if (order.IsKitchenRaised && order.SentForApprovalAtUtc is not null)
        {
            return Result.Failure(PurchaseOrderErrors.SentForApproval); // KLF (M4): finance approves what was sent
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
/// KPW (owner decision 4): «اعتماد وإرسال» - every purchase order, manual or kitchen-raised, is sent by finance:
/// <c>PurchaseOrders.FinanceApprove</c> (403 to a caller who can see the order, 404 otherwise), org-wide. Draft → Sent; an old
/// order still at KitchenApproved is sent the same way (there is no kitchen approval step any more). The order's creator can't
/// send it (409 <c>SameApprover</c>) unless an Admin (<c>Identity.Roles.AssignPermissions</c>). With no supplier the seeded
/// «الجمعية» is put on the order; the supplier must be active; at least one line.
/// </summary>
internal sealed class SendPurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers)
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

        if (!currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove))
        {
            // An order the caller can't see stays 404; one they can see but not approve is 403.
            Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, order.WarehouseId, ct);
            return visible.IsFailure ? Result.Failure(PurchaseOrderErrors.NotFound) : Result.Failure(PurchaseOrderErrors.FinanceApprovalRequired);
        }

        if (order.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.KitchenApproved))
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        // KL-A3 (Q4): a kitchen Draft reaches finance only once the kitchen sends it for approval.
        if (order.IsKitchenRaised && order.SentForApprovalAtUtc is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotSentForApproval);
        }

        var me = Guid.Parse(currentUser.UserId!);
        if (order.CreatedByEmployeeId == me && !currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Failure(PurchaseOrderErrors.SameApprover);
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

        order.Send(me, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SendPurchaseOrderForApprovalValidator : AbstractValidator<SendPurchaseOrderForApprovalCommand>
{
    public SendPurchaseOrderForApprovalValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// KL-A3 (Q4): «إرسال للاعتماد» - the kitchen hands its Draft order to finance. A kitchen-raised Draft only (409
/// <c>NotKitchenDraft</c>); a repeat keeps the first mark. Who: a holder of <c>Kitchen.MaterialRequests.Submit</c> (every
/// kitchen order - the kitchen has no warehouse scope), or <c>PurchaseOrders.Manage</c> within the order's warehouse scope.
/// </summary>
internal sealed class SendPurchaseOrderForApprovalHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SendPurchaseOrderForApprovalCommand>
{
    public async Task<Result> HandleAsync(SendPurchaseOrderForApprovalCommand command, CancellationToken ct = default)
    {
        await PurchaseOrderLock.LockAsync(db, command.Id, ct); // KLF (M4)
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result access = currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit) && order.IsKitchenRaised
            ? Result.Success() // KL-A3: the kitchen sends what it raised
            : await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (access.IsFailure)
        {
            return access;
        }

        if (!order.IsKitchenRaised || order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotKitchenDraft);
        }

        if (!await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == order.Id, ct))
        {
            return Result.Failure(PurchaseOrderErrors.NoLines);
        }

        order.MarkSentForApproval(Guid.TryParse(currentUser.UserId, out Guid me) ? me : null, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KL-A3: who may work on a Draft order. The kitchen (<c>Kitchen.MaterialRequests.Submit</c>) edits its own
/// kitchen-raised Draft while it is not yet sent for approval, wherever it is delivered (the kitchen has no warehouse scope);
/// anyone else needs <c>PurchaseOrders.Manage</c> within the order's warehouse scope (the old rule).</summary>
internal static class KitchenPurchaseOrderAccess
{
    public static bool KitchenSees(ICurrentUser currentUser) =>
        currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit) || currentUser.HasPermission(KitchenPermissions.Purchases.Receive);

    public static bool KitchenMayEdit(ICurrentUser currentUser, PurchaseOrder order) =>
        currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit) && order.IsKitchenRaised
        && order.Status == PurchaseOrderStatus.Draft && order.SentForApprovalAtUtc is null;
}

internal sealed class CancelPurchaseOrderValidator : AbstractValidator<CancelPurchaseOrderCommand>
{
    public CancelPurchaseOrderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500).WithMessage("سبب الإلغاء مطلوب.");
    }
}

/// <summary>Draft or Sent, with a reason. A PO with any non-cancelled receipt → 409
/// <c>PurchaseOrder.HasReceipts</c> (a PartiallyReceived PO is closed short instead - FIX-1 A1). A kitchen PO publishes
/// <c>PurchaseOrderCancelled</c> (FIX-1 A2) so the orders waiting on it go back to AwaitingMaterials.</summary>
internal sealed class CancelPurchaseOrderHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelPurchaseOrderCommand>
{
    public async Task<Result> HandleAsync(CancelPurchaseOrderCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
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

        if (order.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.KitchenApproved or PurchaseOrderStatus.Sent))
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
internal sealed class ClosePurchaseOrderShortHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ClosePurchaseOrderShortCommand>
{
    public async Task<Result> HandleAsync(ClosePurchaseOrderShortCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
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
