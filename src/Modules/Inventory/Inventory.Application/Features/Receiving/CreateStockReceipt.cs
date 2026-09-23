using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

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
internal sealed class CreateStockReceiptHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<CreateStockReceiptCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateStockReceiptCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (!await db.Suppliers.AnyAsync(s => s.Id == command.SupplierId, ct))
        {
            return Result.Failure<Guid>(ReceivingErrors.SupplierNotFound);
        }

        if (!await db.ContributionKinds.AnyAsync(k => k.Id == command.ContributionKindId, ct))
        {
            return Result.Failure<Guid>(ReceivingErrors.ContributionKindNotFound);
        }

        string number = await DocumentNumbering.NextAsync(db, "rcv_number_seq", "RCV", 6, ct);
        var receivedByEmployeeId = Guid.Parse(currentUser.UserId!);

        var receipt = StockReceipt.Create(
            number, command.SupplierId, command.WarehouseId, command.ContributionKindId, command.ReceiptDate,
            command.ReferenceNumber, receivedByEmployeeId, command.Notes);

        db.StockReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return Result.Success(receipt.Id);
    }
}
