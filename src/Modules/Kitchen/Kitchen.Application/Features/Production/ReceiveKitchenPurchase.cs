using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class ReceiveKitchenPurchaseValidator : AbstractValidator<ReceiveKitchenPurchaseCommand>
{
    public ReceiveKitchenPurchaseValidator()
    {
        RuleFor(c => c.Lines).NotEmpty().WithMessage("أضف بندًا واحدًا على الأقل.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0).LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية المستلمة أكبر من صفر.");
            l.RuleFor(x => x.Rate).GreaterThan(0).LessThanOrEqualTo(10_000_000m).WithMessage("أدخل سعر الوحدة.");
        });
        RuleFor(c => c.Lines).Must(ls => ls is null || ls.Select(l => l.PurchaseOrderLineId).Distinct().Count() == ls.Count)
            .WithMessage("كل بند من أمر الشراء يُذكر مرة واحدة.");
        RuleFor(c => c.Notes).MaximumLength(450);
    }
}

/// <summary>
/// KD-4: the kitchen receives a sent purchase order delivered to its own store - one purchase receipt (V3 PR) with the
/// quantity and the real price per line, and the supplier's invoice as an optional attachment, created and submitted through
/// the Inventory contract in the kitchen command's transaction. Inventory's own rules run unchanged (the PO must be Sent or
/// PartiallyReceived, lines on the order, no over-receive); the PO's <c>PurchaseOrderReceived</c> event then attributes the
/// goods to the kitchen lines and refreshes readiness after commit (the inbox handler); the readiness lock is still taken first, as for every kitchen-stock write.
/// Order: the PO resolves to its kitchen (404 when not a kitchen store's) → kitchen write scope (404 / 409) → file size → readiness lock → post.
/// </summary>
internal sealed class ReceiveKitchenPurchaseHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IWarehouseDirectory warehouses, ICurrentUser currentUser)
    : ICommandHandler<ReceiveKitchenPurchaseCommand, ReceiveTransferResult>
{
    public async Task<Result<ReceiveTransferResult>> HandleAsync(ReceiveKitchenPurchaseCommand command, CancellationToken ct = default)
    {
        PurchaseOrderRef? po = (await purchaseOrders.GetAsync([command.PurchaseOrderId], ct)).FirstOrDefault();
        // The kitchen comes from the PO's warehouse (a kitchen store carries its KitchenId; StoreWarehouseId is only a cache).
        Guid? kitchenId = po is null ? null : (await warehouses.GetAllAsync("Kitchen", ct)).FirstOrDefault(w => w.Id == po.WarehouseId)?.KitchenId;
        if (kitchenId is null)
        {
            return SupplyErrors.PurchaseOrderNotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, kitchenId.Value, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (command.FileTooLarge)
        {
            return SupplyErrors.PurchaseFileTooLarge;
        }

        // Stock enters the kitchen store: the same key every kitchen-stock writer takes before its first write.
        await KitchenReadinessLock.AcquireAsync(db, kitchenId.Value, ct);

        KitchenAttachmentInput? file = command.FileContent is { Length: > 0 } content && !string.IsNullOrWhiteSpace(command.FileName)
            ? new KitchenAttachmentInput(command.FileName!, content)
            : null;
        Result<KitchenPostedDoc> received = await stock.ReceivePurchaseAsync(
            db, kitchenId.Value, command.PurchaseOrderId, [.. command.Lines.Select(l => new KitchenPurchaseReceiveLine(l.PurchaseOrderLineId, l.Qty, l.Rate, l.UpdatePrice))],
            string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(), file, ct);
        if (received.IsFailure)
        {
            return received.Error;
        }

        await db.SaveChangesAsync(ct);
        bool money = CostVisibility.Visible(currentUser);
        return new ReceiveTransferResult(received.Value!.DocumentId, received.Value.Number, [.. received.Value.Lines.Select(TransferLines.Item).Select(i => CostVisibility.Redact(i, money))]);
    }
}
