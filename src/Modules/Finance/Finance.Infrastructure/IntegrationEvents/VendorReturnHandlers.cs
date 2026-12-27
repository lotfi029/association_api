using System.Globalization;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>
/// PO-6S (G1): a vendor's purchase return was submitted in Inventory - record a Draft income «مرتجع مشتريات» (the vendor
/// owes the returned goods' value) on the fund its receipt was paid from, else the one that serves the kitchen or the store. The receipt handler's rules:
/// never throws for a business reason (flags <c>NeedsReview</c> instead), idempotent on <c>SourceReceiptId</c> = the return
/// document's id, kitchen or store by the purchase order or warehouse. No account - the accountant picks it and posts when the money (or credit) arrives.
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to an Inventory event. Listed in CLAUDE.md.</para>
/// </summary>
internal sealed class VendorReturnConfirmedHandler(FinanceDbContext db, IPurchaseOrderDirectory purchaseOrders) : IIntegrationEventHandler<VendorReturnConfirmed>
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(VendorReturnConfirmed @event, CancellationToken ct)
    {
        if (await db.FinancialTransactions.AnyAsync(t => t.SourceReceiptId == @event.ReturnId, ct))
        {
            return;
        }

        bool forKitchen = await purchaseOrders.IsForKitchenAsync(@event.PurchaseOrderId, @event.WarehouseId, ct);
        // The money goes back to the fund that paid for the goods, even if another one serves the module by now.
        Guid? paidBy = @event.OriginalReceiptId is Guid receiptId
            ? await db.FinancialTransactions.Where(t => t.SourceReceiptId == receiptId).Select(t => (Guid?)t.FundId).FirstOrDefaultAsync(ct)
            : null;
        Guid fundId = paidBy ?? await ModuleFund.IdAsync(db, forKitchen ? FundModule.Kitchen : FundModule.Inventory, ct);
        Fund fund = await db.Funds.FirstAsync(f => f.Id == fundId, ct);

        List<string> reasons = [];
        if (!fund.IsActive)
        {
            reasons.Add(FinancialTransaction.FundInactiveReason);
        }

        TransactionCategory? category = await db.TransactionCategories
            .FirstOrDefaultAsync(c => c.Code == TransactionCategory.SystemCodes.PurchaseReturns, ct);
        if (category is null || !category.IsActive)
        {
            reasons.Add("تصنيف مرتجع المشتريات غير موجود أو غير نشط");
        }

        if (@event.UnvaluedLineCount > 0)
        {
            reasons.Add(@event.ValuedLineCount == 0
                ? "بلا سعر - لا يوجد بند مسعَّر في المرتجع"
                : $"بنود بلا سعر في المرتجع: {@event.UnvaluedLineCount}");
        }

        if (@event.ValuedTotal > FinancialTransaction.MaxAmount)
        {
            reasons.Add($"قيمة المرتجع {@event.ValuedTotal.ToString("0.00", CultureInfo.InvariantCulture)} تتجاوز الحد الأقصى للحركة");
        }

        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        decimal amount = Math.Clamp(@event.ValuedTotal, 0m, FinancialTransaction.MaxAmount);
        db.FinancialTransactions.Add(FinancialTransaction.NewSystemPurchaseReturnDraft(
            number, @event.ReturnDate, amount, fund.Id, fund.Kind, category?.IsActive == true ? category.Id : null, @event.SupplierId,
            @event.ReturnId, @event.PurchaseOrderId, forKitchen, @event.ReturnNumber, $"مرتجع مشتريات {@event.ReturnNumber}",
            reasons.Count == 0 ? null : string.Join("؛ ", reasons)).ValueOrThrow());
        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}

/// <summary>PO-6S (G1): a submitted purchase return was cancelled - the receipt-cancel rule
/// (<see cref="VendorReceiptCancelledHandler"/>) on the return's income. <b>AMS0002-exempt, per-method</b>, same reasoning.</summary>
internal sealed class VendorReturnCancelledHandler(FinanceDbContext db, TimeProvider timeProvider) : IIntegrationEventHandler<VendorReturnCancelled>
{
    public const string CancelReason = "أُلغي مرتجع المشتريات";
    private const string ApprovedReason = "أُلغي مرتجع المشتريات بعد ترحيل القبض - راجِع وعكِس إن لزم";

#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(VendorReturnCancelled @event, CancellationToken ct)
    {
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialTransactions\" WHERE \"SourceReceiptId\" = {@event.ReturnId} FOR UPDATE")
            .ToListAsync(ct);
        FinancialTransaction? draft = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.SourceReceiptId == @event.ReturnId, ct);
        if (draft is null)
        {
            return;
        }

        switch (draft.Status)
        {
            case TransactionStatus.Draft or TransactionStatus.PendingApproval:
                draft.Cancel(null, timeProvider.GetUtcNow().UtcDateTime, CancelReason).ThrowIfFailed();
                break;
            case TransactionStatus.Approved when !draft.NeedsReview || draft.NeedsReviewReason?.Contains(ApprovedReason, StringComparison.Ordinal) != true:
                draft.FlagNeedsReview(ApprovedReason).ThrowIfFailed();
                break;
            default:
                return;
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}
