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
using Inventory.Infrastructure.Seasons;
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

    public static async Task<bool> SupplierIsActiveAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        IReadOnlyList<SupplierRef> found = await suppliers.GetAsync([supplierId], ct);
        return found.Count > 0 && found[0].IsActive;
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
        // KD-3: the finance approver sees every kitchen-raised order (org-wide), besides what the warehouse scope gives.
        IQueryable<PurchaseOrder> orders = currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove)
            ? db.PurchaseOrders.Where(p => p.Source != PurchaseOrderSource.Manual || scoped.Any(x => x.Id == p.Id))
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

        if (query.KitchenId is { } kitchenId)
        {
            orders = orders.Where(p => p.SourceKitchenId == kitchenId || db.Warehouses.Any(w => w.Id == p.WarehouseId && w.KitchenId == kitchenId));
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
                p.SourceKitchenId,
                p.CreatedAtUtc,
                WarehouseNameAr = db.Warehouses.Where(w => w.Id == p.WarehouseId).Select(w => w.NameAr).FirstOrDefault(),
                StoreKitchenId = db.Warehouses.Where(w => w.Id == p.WarehouseId).Select(w => w.KitchenId).FirstOrDefault(),
                LineCount = db.PurchaseOrderLines.Count(l => l.PurchaseOrderId == p.Id),
                Ordered = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.Quantity) ?? 0,
                Received = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == p.Id).Sum(l => (decimal?)l.ReceivedQuantity) ?? 0,
            })
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, rows.Select(r => r.SupplierId), ct);
        List<PurchaseOrderSummary> items =
        [
            .. rows.Select(r => new PurchaseOrderSummary(
                r.Id, r.Number, r.WarehouseId, r.WarehouseNameAr, r.StoreKitchenId ?? r.SourceKitchenId, r.SupplierId,
                r.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, r.Source.ToString(), r.Status.ToString(),
                r.LineCount, r.Ordered, r.Received, r.CreatedAtUtc)),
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
        bool financeSees = order.IsKitchenRaised && currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove); // KD-3
        if (scope.IsFailure && !financeSees)
        {
            return Result.Failure<PurchaseOrderDetail>(PurchaseOrderErrors.NotFound);
        }

        var warehouse = await db.Warehouses.Where(w => w.Id == order.WarehouseId).Select(w => new { w.NameAr, w.KitchenId }).FirstAsync(ct);
        List<PurchaseOrderLineDetail> lines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == order.Id)
            .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Id)
            .Select(l => new PurchaseOrderLineDetail(
                l.Id, l.ProductId, db.Items.Where(p => p.Id == l.ProductId).Select(p => p.NameAr).FirstOrDefault(), l.Quantity, l.ReceivedQuantity, l.Notes,
                l.EstimatedUnitCost, l.UomId, l.ConversionFactor))
            .ToListAsync(ct);
        Dictionary<Guid, string> supplierNames = await PurchaseOrderReads.SupplierNamesAsync(suppliers, [order.SupplierId], ct);

        return Result.Success(new PurchaseOrderDetail(
            order.Id, order.Number, order.WarehouseId, warehouse.NameAr, warehouse.KitchenId ?? order.SourceKitchenId, order.SupplierId,
            order.SupplierId is { } s ? supplierNames.GetValueOrDefault(s) : null, order.Source.ToString(), order.Status.ToString(),
            order.SourceKitchenId, null, null, null, null, order.Notes, // KV2-K11: the pre-V2 kitchen origin fields are always null (KitchenLineId replaces them)
            order.CancelReason, order.CreatedAtUtc, order.SentAtUtc, lines, order.SeasonId, order.KitchenLineId,
            order.KitchenLineId is null ? null : order.ExternalRefNumber, order.RequestedDeliveryDate,
            order.KitchenRequestId, order.KitchenRequestId is null ? null : order.ExternalRefNumber,
            order.KitchenApprovedByEmployeeId, order.KitchenApprovedAtUtc, order.SentByEmployeeId));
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
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IKitchenSeasonReader seasons)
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

        if (command.SupplierId is { } supplierId && !await PurchaseOrderReads.SupplierIsActiveAsync(suppliers, supplierId, ct))
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.SupplierNotFound);
        }

        // SE-A1 (E3/N4): a PO for a kitchen store needs, and is stamped with, the kitchen's Active season.
        Result<Guid?> season = await KitchenStoreSeason.ResolveAsync(db, seasons, command.WarehouseId, null, required: true, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        Result<PurchaseOrder> orderResult = PurchaseOrder.Create(
            Guid.CreateVersion7(), number, command.WarehouseId, command.SupplierId, PurchaseOrderSource.Manual,
            null, null, null, null, command.Notes, Guid.Parse(currentUser.UserId!));
        if (orderResult.IsFailure)
        {
            return orderResult.Error;
        }

        PurchaseOrder order = orderResult.Value!;
        order.StampSeason(season.Value);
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
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IKitchenSeasonReader seasons)
    : ICommandHandler<UpdatePurchaseOrderHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdatePurchaseOrderHeaderCommand command, CancellationToken ct = default)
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

        if (command.SupplierId is { } supplierId && !await PurchaseOrderReads.SupplierIsActiveAsync(suppliers, supplierId, ct))
        {
            return Result.Failure(PurchaseOrderErrors.SupplierNotFound);
        }

        if (command.WarehouseId != order.WarehouseId)
        {
            // SE-A1 (N4): a warehouse change re-derives the season (a kitchen-raised PO keeps its kitchen).
            Result<Guid?> season = await KitchenStoreSeason.ResolveAsync(db, seasons, command.WarehouseId, order.SourceKitchenId, required: true, ct);
            if (season.IsFailure)
            {
                return Result.Failure(season.Error);
            }

            order.StampSeason(season.Value);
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
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.PurchaseOrderId, ct);
        if (order is null)
        {
            return Result.Failure<Guid>(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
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

internal sealed class UpdatePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<UpdatePurchaseOrderLineCommand>
{
    public async Task<Result> HandleAsync(UpdatePurchaseOrderLineCommand command, CancellationToken ct = default)
    {
        PurchaseOrderLine? line = await db.PurchaseOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(PurchaseOrderErrors.LineNotFound);
        }

        PurchaseOrder order = await db.PurchaseOrders.FirstAsync(p => p.Id == line.PurchaseOrderId, ct);
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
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
internal sealed class RemovePurchaseOrderLineHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<RemovePurchaseOrderLineCommand>
{
    public async Task<Result> HandleAsync(RemovePurchaseOrderLineCommand command, CancellationToken ct = default)
    {
        PurchaseOrderLine? line = await db.PurchaseOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(PurchaseOrderErrors.LineNotFound);
        }

        PurchaseOrder order = await db.PurchaseOrders.FirstAsync(p => p.Id == line.PurchaseOrderId, ct);
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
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

/// <summary>Draft → Sent. A supplier is required (400 <c>PurchaseOrder.SupplierRequired</c>), and at least
/// one line.</summary>
/// <summary>
/// The send. A manual order: Draft → Sent on <c>PurchaseOrders.Manage</c> in its warehouse (unchanged). KD-3, a kitchen-raised
/// order: the finance approval - <c>PurchaseOrders.FinanceApprove</c> (403 otherwise), org-wide; only a KitchenApproved order
/// (a Draft → 409 <c>KitchenApprovalRequired</c>), never by the person who kitchen-approved it (409 <c>SameApprover</c>) unless that
/// person is an Admin (<c>Identity.Roles.AssignPermissions</c>).
/// </summary>
internal sealed class SendPurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : ICommandHandler<SendPurchaseOrderCommand>
{
    public async Task<Result> HandleAsync(SendPurchaseOrderCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        var me = Guid.Parse(currentUser.UserId!);
        if (order.IsKitchenRaised)
        {
            if (!currentUser.HasPermission(InventoryPermissions.PurchaseOrders.FinanceApprove))
            {
                // A kitchen order the caller can't see stays 404; one they can see but not approve is 403.
                Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, order.WarehouseId, ct);
                return visible.IsFailure ? Result.Failure(PurchaseOrderErrors.NotFound) : Result.Failure(PurchaseOrderErrors.FinanceApprovalRequired);
            }

            if (order.Status == PurchaseOrderStatus.Draft)
            {
                return Result.Failure(PurchaseOrderErrors.KitchenApprovalRequired);
            }

            if (order.Status != PurchaseOrderStatus.KitchenApproved)
            {
                return Result.Failure(PurchaseOrderErrors.NotEditable);
            }

            // Owner (2026-12-02): Admin (the holder of Identity.Roles.AssignPermissions, the escape hatch G5/G6 already use)
            // may give both approvals; every other approver still needs a second person.
            if (order.KitchenApprovedByEmployeeId == me && !currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
            {
                return Result.Failure(PurchaseOrderErrors.SameApprover);
            }
        }
        else
        {
            Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, order.WarehouseId, InventoryPermissions.PurchaseOrders.Manage, ct);
            if (scope.IsFailure)
            {
                return scope;
            }

            if (order.Status != PurchaseOrderStatus.Draft)
            {
                return Result.Failure(PurchaseOrderErrors.NotEditable);
            }
        }

        if (order.SupplierId is null)
        {
            return Result.Failure(PurchaseOrderErrors.SupplierRequired);
        }

        // RVF: the supplier may have been deactivated since the draft was written.
        if (!await PurchaseOrderReads.SupplierIsActiveAsync(suppliers, order.SupplierId.Value, ct))
        {
            return Result.Failure(PurchaseOrderErrors.SupplierNotFound);
        }

        if (!await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == order.Id, ct))
        {
            return Result.Failure(PurchaseOrderErrors.NoLines);
        }

        order.Send(me, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class KitchenApprovePurchaseOrderValidator : AbstractValidator<KitchenApprovePurchaseOrderCommand>
{
    public KitchenApprovePurchaseOrderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Lines).Must(l => l is null || l.Count <= 500).WithMessage("عدد البنود كبير جدًا.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.LineId).NotEmpty();
            l.RuleFor(x => x.EstimatedUnitCost).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000m)
                .PrecisionScale(18, 2, true).When(x => x.EstimatedUnitCost is not null).WithMessage("السعر التقديري غير صالح.");
        });
    }
}

/// <summary>
/// KD-3: the kitchen's approval of a kitchen-raised Draft order (<c>Kitchen.Purchases.Approve</c>): the order's warehouse in
/// the caller's view scope (404), Draft (409), a vendor - the given one or the draft's - active and of type Vendor (409
/// <c>VendorRequired</c>), at least one line. The estimates given replace the lines' (the real price is typed at receipt).
/// </summary>
internal sealed class KitchenApprovePurchaseOrderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : ICommandHandler<KitchenApprovePurchaseOrderCommand>
{
    public async Task<Result> HandleAsync(KitchenApprovePurchaseOrderCommand command, CancellationToken ct = default)
    {
        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (order is null)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, order.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(PurchaseOrderErrors.NotFound);
        }

        if (!order.IsKitchenRaised)
        {
            return Result.Failure(PurchaseOrderErrors.NotKitchenRaised);
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Failure(PurchaseOrderErrors.NotEditable);
        }

        Guid? supplierId = command.SupplierId ?? order.SupplierId;
        if (supplierId is null)
        {
            return Result.Failure(PurchaseOrderErrors.VendorRequired);
        }

        IReadOnlyList<SupplierRef> found = await suppliers.GetAsync([supplierId.Value], ct);
        if (found.Count == 0 || !found[0].IsActive || found[0].SupplierType != "Vendor")
        {
            return Result.Failure(PurchaseOrderErrors.VendorRequired);
        }

        List<PurchaseOrderLine> lines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure(PurchaseOrderErrors.NoLines);
        }

        foreach (KitchenApprovePurchaseOrderLine given in command.Lines ?? [])
        {
            PurchaseOrderLine? line = lines.FirstOrDefault(l => l.Id == given.LineId);
            if (line is null)
            {
                return Result.Failure(PurchaseOrderErrors.LineNotFound);
            }

            line.SetEstimate(given.EstimatedUnitCost);
        }

        Result approved = order.KitchenApprove(Guid.Parse(currentUser.UserId!), supplierId, timeProvider.GetUtcNow().UtcDateTime);
        if (approved.IsFailure)
        {
            return approved;
        }

        order.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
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

        if (await PurchaseOrderReceiving.KitchenIdAsync(db, order, ct) is { } kitchenId)
        {
            db.Outbox().Enqueue(new PurchaseOrderCancelled(Guid.CreateVersion7(), timeProvider.GetUtcNow(), order.Id, order.WarehouseId, kitchenId, order.KitchenLineId));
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
