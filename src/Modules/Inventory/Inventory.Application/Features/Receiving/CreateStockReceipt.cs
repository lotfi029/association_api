using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Seasons;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Receiving;

internal sealed class CreateStockReceiptValidator : AbstractValidator<CreateStockReceiptCommand>
{
    public CreateStockReceiptValidator()
    {
        RuleFor(c => c.SupplierId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.ContributionKindId).NotEmpty();
        RuleFor(c => c.ReferenceNumber).MaximumLength(100);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Receipts.Create. FR-RCV-001: header only, Draft - lines are added
/// separately (freely editable while Draft, FR-RCV-004). <c>ReceivedByEmployeeId</c> is the
/// caller, never a request field.</summary>
internal sealed class CreateStockReceiptHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory supplierDirectory,
    IKitchenSeasonReader seasons)
    : ICommandHandler<CreateStockReceiptCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateStockReceiptCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.Receipts.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // SE-A1 (E3/N4): a receipt into a kitchen store needs, and is stamped with, the kitchen's Active season.
        Result<Guid?> season = await KitchenStoreSeason.ResolveAsync(db, seasons, command.WarehouseId, null, required: true, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        // split-sup-ben Phase 3: Supplier now lives in its own module/schema - existence is
        // checked through ISupplierDirectory rather than a direct db.Suppliers query.
        if ((await supplierDirectory.GetAsync([command.SupplierId], ct)).Count == 0)
        {
            return Result.Failure<Guid>(ReceivingErrors.SupplierNotFound);
        }

        Domain.Lookups.ContributionKind? kind = await db.ContributionKinds.FirstOrDefaultAsync(k => k.Id == command.ContributionKindId, ct);
        if (kind is null)
        {
            return Result.Failure<Guid>(ReceivingErrors.ContributionKindNotFound);
        }

        // INV-FIX-5/M8: checked here too, not only at confirm - a Draft built against an
        // inactive or non-routing kind would otherwise only fail after lines were already added.
        if (!kind.IsActive)
        {
            return Result.Failure<Guid>(ReceivingErrors.ContributionKindInactive);
        }

        if (!kind.RoutesToInventory)
        {
            return Result.Failure<Guid>(ReceivingErrors.KindDoesNotRouteToInventory);
        }

        // KS-A2 (P9): a receipt may deliver against a Sent/PartiallyReceived purchase order of the same
        // warehouse and supplier.
        if (command.PurchaseOrderId is { } purchaseOrderId)
        {
            bool matches = await db.PurchaseOrders.AnyAsync(p =>
                p.Id == purchaseOrderId && p.WarehouseId == command.WarehouseId && p.SupplierId == command.SupplierId
                && (p.Status == Domain.Enums.PurchaseOrderStatus.Sent || p.Status == Domain.Enums.PurchaseOrderStatus.PartiallyReceived), ct);
            if (!matches)
            {
                return Result.Failure<Guid>(ReceivingErrors.PurchaseOrderMismatch);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "rcv_number_seq", "RCV", 6, ct);
        var receivedByEmployeeId = Guid.Parse(currentUser.UserId!);

        Result<StockReceipt> receiptResult = StockReceipt.Create(
            number, command.SupplierId, command.WarehouseId, command.ContributionKindId, command.ReceiptDate,
            command.ReferenceNumber, receivedByEmployeeId, command.Notes);
        if (receiptResult.IsFailure)
        {
            return receiptResult.Error;
        }

        StockReceipt receipt = receiptResult.Value!;

        receipt.LinkPurchaseOrder(command.PurchaseOrderId);
        receipt.StampSeason(season.Value);
        db.StockReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return Result.Success(receipt.Id);
    }
}
