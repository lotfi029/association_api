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
using Microsoft.EntityFrameworkCore;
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
/// KD-4: the kitchen receives a sent purchase order delivered to one of the kitchen warehouses - one purchase receipt (V3 PR) with the
/// quantity and the real price per line, and the supplier's invoice as an optional attachment, created and submitted through
/// the Inventory contract in the kitchen command's transaction. Inventory's own rules run unchanged (the PO must be Sent or
/// PartiallyReceived, lines on the order, no over-receive); the PO's <c>PurchaseOrderReceived</c> event then attributes the
/// goods to the kitchen lines and refreshes readiness after commit (the inbox handler); the readiness lock is still taken before the first write, as for every kitchen-stock write.
/// Order: the request key → the PO resolves to its kitchen (404 when not a kitchen warehouse's) → kitchen write scope (404 / 409) → file size → readiness lock → post.
/// </summary>
internal sealed class ReceiveKitchenPurchaseHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<ReceiveKitchenPurchaseCommand, ReceiveTransferResult>
{
    public Task<Result<ReceiveTransferResult>> HandleAsync(ReceiveKitchenPurchaseCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.PurchaseReceipt, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            a => CostVisibility.Redact(a, CostVisibility.Visible(currentUser)), ct);

    private async Task<Result<ReceiveTransferResult>> SaveAsync(ReceiveKitchenPurchaseCommand command, CancellationToken ct)
    {
        PurchaseOrderRef? po = (await purchaseOrders.GetAsync([command.PurchaseOrderId], ct)).FirstOrDefault();
        // KL-A6: the kitchen receives only a PO bound for one of its warehouses («مخازن المطبخ»); any other PO is received in Inventory.
        if (po is null || !await db.KitchenWarehouses.AsNoTracking().AnyAsync(w => w.WarehouseId == po.WarehouseId, ct))
        {
            return SupplyErrors.PurchaseOrderNotFound;
        }


        if (command.FileTooLarge)
        {
            return SupplyErrors.PurchaseFileTooLarge;
        }

        // Stock enters a kitchen warehouse: the same key every kitchen-stock writer takes before its first write.
        await KitchenReadinessLock.AcquireAsync(db, ct);

        KitchenAttachmentInput? file = command.FileContent is { Length: > 0 } content && !string.IsNullOrWhiteSpace(command.FileName)
            ? new KitchenAttachmentInput(command.FileName!, content)
            : null;
        Result<KitchenPostedDoc> received = await stock.ReceivePurchaseAsync(
            db, command.PurchaseOrderId, [.. command.Lines.Select(l => new KitchenPurchaseReceiveLine(l.PurchaseOrderLineId, l.Qty, l.Rate, l.UpdatePrice))],
            string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(), file, ct);
        if (received.IsFailure)
        {
            return received.Error;
        }

        await db.SaveChangesAsync(ct);
        return new ReceiveTransferResult(received.Value!.DocumentId, received.Value.Number, [.. received.Value.Lines.Select(TransferLines.Item)]);
    }
}
