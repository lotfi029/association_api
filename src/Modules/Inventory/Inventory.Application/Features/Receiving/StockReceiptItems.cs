using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Batches;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Receiving;

internal sealed class AddStockReceiptItemValidator : AbstractValidator<AddStockReceiptItemCommand>
{
    public AddStockReceiptItemValidator()
    {
        RuleFor(c => c.ReceiptId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
        RuleFor(c => c.BatchNumber).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
        // INV-FIX-2/C5(d): the column is numeric(18,2) - a value with more than 2 decimal places
        // (e.g. 25.005) would otherwise miss BatchResolver's own exact-match lookup, fail to find
        // an existing implicit batch, and the database's own rounding on insert would then land a
        // SECOND, silently different value than what the caller thought they sent.
        RuleFor(c => c.UnitValue).Must(BeAtMostTwoDecimalPlaces).WithMessage("Unit value can have at most 2 decimal places.");
    }

    private static bool BeAtMostTwoDecimalPlaces(decimal? value) => value is null || decimal.Round(value.Value, 2) == value.Value;
}

/// <summary>Inventory.Receipts.Update (line management is part of editing a Draft, FR-RCV-004).
/// FR-RCV-002: a batch-tracked product's line requires a batch number and expiry date; where the
/// product carries a shelf life and no expiry was given, it defaults to receipt date + shelf life,
/// remaining editable.</summary>
internal sealed class AddStockReceiptItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<AddStockReceiptItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddStockReceiptItemCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.ReceiptId, ct);
        if (receipt is null)
        {
            return Result.Failure<Guid>(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Update, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (receipt.Status != Domain.Enums.ReceiptStatus.Draft)
        {
            return Result.Failure<Guid>(ReceivingErrors.NotDraft);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<Guid>(ReceivingErrors.ProductNotFound);
        }

        // INV-FIX-5/M8, matching AddDistributionItemHandler's own check.
        bool allowsFractions = await db.UnitsOfMeasure
            .Where(u => u.Id == product.UnitOfMeasureId)
            .Select(u => u.AllowsFractions)
            .FirstOrDefaultAsync(ct);

        if (!allowsFractions && command.Quantity != Math.Truncate(command.Quantity))
        {
            return Result.Failure<Guid>(ReceivingErrors.QuantityMustBeInteger);
        }

        // INV-FIX-7/R6: the expiry is NEVER derived and stored on the line - only the caller's own
        // typed value goes here. A batch-tracked line still needs SOME path to an expiry (the
        // caller's own value, or a shelf life the confirm-time batch creation can derive from), but
        // deriving and storing it here made every re-receipt of the same batch number carry its OWN
        // freshly re-derived expiry, which then conflicted with the batch's real (first-received)
        // expiry at confirm - see ConfirmStockReceiptHandler.GetOrCreateReceivedBatchAsync, which is
        // the only place a shelf-life-derived expiry is now computed, and only for a brand NEW batch.
        if (product.IsBatchTracked)
        {
            bool hasExpiryPath = command.ExpiryDate is not null || product.ShelfLifeDays is not null;
            if (string.IsNullOrWhiteSpace(command.BatchNumber) || !hasExpiryPath)
            {
                return Result.Failure<Guid>(ReceivingErrors.BatchNumberRequired);
            }

            // INV-FIX-7/R12: "(none)" is ADR-INV-003's own reserved literal for the untracked
            // implicit batch - a batch-tracked product must never be given it as a real batch number.
            if (command.BatchNumber == ProductBatch.UntrackedBatchNumber)
            {
                return Result.Failure<Guid>(ReceivingErrors.ReservedBatchNumber);
            }
        }

        // LR (plan §4.1): a lendable line becomes that many units at confirm - a whole quantity, and one serial per unit
        // when serials are given.
        Result lendable = LendableReceiptLines.Check(product, command.Quantity, command.SerialNumbers);
        if (lendable.IsFailure)
        {
            return lendable.Error;
        }

        Result<StockReceiptItem> itemResult = StockReceiptItem.Create(
            receipt.Id, command.ProductId, command.Quantity, command.BatchNumber, command.ExpiryDate, command.UnitValue, command.Notes);
        if (itemResult.IsFailure)
        {
            return itemResult.Error;
        }

        StockReceiptItem item = itemResult.Value!;
        item.SetSerialNumbers(product.IsLendable ? command.SerialNumbers : null);

        db.StockReceiptItems.Add(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm/Cancel racing this line edit sees a concurrency conflict.
        receipt.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(item.Id);
    }
}

internal sealed class UpdateStockReceiptItemValidator : AbstractValidator<UpdateStockReceiptItemCommand>
{
    public UpdateStockReceiptItemValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
        RuleFor(c => c.BatchNumber).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
        // INV-FIX-2/C5(d): same reasoning as AddStockReceiptItemValidator's own rule.
        RuleFor(c => c.UnitValue).Must(v => v is null || decimal.Round(v.Value, 2) == v.Value).WithMessage("Unit value can have at most 2 decimal places.");
    }
}

internal sealed class UpdateStockReceiptItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<UpdateStockReceiptItemCommand>
{
    public async Task<Result> HandleAsync(UpdateStockReceiptItemCommand command, CancellationToken ct = default)
    {
        StockReceiptItem? item = await db.StockReceiptItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(ReceivingErrors.ItemNotFound);
        }

        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == item.ReceiptId, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Update, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != Domain.Enums.ReceiptStatus.Draft)
        {
            return Result.Failure(ReceivingErrors.NotDraft);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == item.ProductId, ct);
        if (product is not null)
        {
            // INV-FIX-5/M8, matching AddStockReceiptItemHandler's own check.
            bool allowsFractions = await db.UnitsOfMeasure
                .Where(u => u.Id == product.UnitOfMeasureId)
                .Select(u => u.AllowsFractions)
                .FirstOrDefaultAsync(ct);

            if (!allowsFractions && command.Quantity != Math.Truncate(command.Quantity))
            {
                return Result.Failure(ReceivingErrors.QuantityMustBeInteger);
            }
        }

        // INV-FIX-7/R6: same reasoning as AddStockReceiptItemHandler's own doc comment - never
        // derive-and-store the expiry here.
        if (product is not null && product.IsBatchTracked)
        {
            bool hasExpiryPath = command.ExpiryDate is not null || product.ShelfLifeDays is not null;
            if (string.IsNullOrWhiteSpace(command.BatchNumber) || !hasExpiryPath)
            {
                return Result.Failure(ReceivingErrors.BatchNumberRequired);
            }

            // INV-FIX-7/R12: same reserved-literal check as AddStockReceiptItemHandler.
            if (command.BatchNumber == ProductBatch.UntrackedBatchNumber)
            {
                return Result.Failure(ReceivingErrors.ReservedBatchNumber);
            }
        }

        if (product is not null)
        {
            Result lendable = LendableReceiptLines.Check(product, command.Quantity, command.SerialNumbers);
            if (lendable.IsFailure)
            {
                return lendable.Error;
            }
        }

        Result updateResult = item.Update(command.Quantity, command.BatchNumber, command.ExpiryDate, command.UnitValue, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        item.SetSerialNumbers(product?.IsLendable == true ? command.SerialNumbers : null);

        // INV-FIX-1/H9: bump the header's own xmin so a Confirm/Cancel racing this line edit sees a concurrency conflict.
        receipt.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RemoveStockReceiptItemValidator : AbstractValidator<RemoveStockReceiptItemCommand>
{
    public RemoveStockReceiptItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Receipts.Update. A real (hard) delete, a deliberate BR-007 exception like
/// SEC-2's override reset - nothing has happened to a Draft line yet (no stock movement, no
/// confirmed fact), so there is nothing to preserve a record of.</summary>
internal sealed class RemoveStockReceiptItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<RemoveStockReceiptItemCommand>
{
    public async Task<Result> HandleAsync(RemoveStockReceiptItemCommand command, CancellationToken ct = default)
    {
        StockReceiptItem? item = await db.StockReceiptItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(ReceivingErrors.ItemNotFound);
        }

        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == item.ReceiptId, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Update, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != Domain.Enums.ReceiptStatus.Draft)
        {
            return Result.Failure(ReceivingErrors.NotDraft);
        }

        db.StockReceiptItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm/Cancel racing this line edit sees a concurrency conflict.
        receipt.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>LR (plan §4.1, §11 "Receipt line for a lendable product"): a lendable line is a whole number of units (each
/// becomes an <c>AST_</c> unit at confirm); serials, when given, are one per unit, distinct and ≤ 100 characters.</summary>
internal static class LendableReceiptLines
{
    public const int MaxUnitsPerLine = 500;

    public static Result Check(Product product, decimal quantity, IReadOnlyList<string>? serials)
    {
        if (!product.IsLendable)
        {
            return Result.Success();
        }

        if (quantity != Math.Truncate(quantity) || quantity > MaxUnitsPerLine)
        {
            return Result.Failure(ReceivingErrors.QuantityMustBeInteger);
        }

        if (serials is null || serials.Count == 0)
        {
            return Result.Success();
        }

        bool valid = serials.Count == (int)quantity
            && serials.All(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= 100)
            && serials.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == serials.Count;
        return valid ? Result.Success() : Result.Failure(ReceivingErrors.SerialCountMismatch);
    }
}
