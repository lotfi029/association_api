using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class ReduceProductionExtraValidator : AbstractValidator<ReduceProductionExtraCommand>
{
    public ReduceProductionExtraValidator()
    {
        RuleFor(c => c.Quantity).GreaterThan(0).WithMessage("الكمية الجديدة يجب أن تكون أكبر من صفر.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بحد أقصى ثلاث خانات عشرية.");
        RuleFor(c => c.Note).NotEmpty().WithMessage("اكتب سبب التخفيض.")
            .Must(n => n is null || n.Trim().Length is >= 3 and <= 400).WithMessage("سبب التخفيض من 3 إلى 400 حرف.");
    }
}

/// <summary>
/// KX (C5, R2) + KXF-1 (H1, F3, F6): <c>Kitchen.Extras.Cancel</c> - lower an APPROVED extra (typically after its purchase
/// order was cancelled or the sponsor changed their mind). What the extra's requests hold is read from the requests
/// (<c>ExtraRequests.OutstandingAsync</c>, both sides), never from <c>MaterialRequestId</c>. The new quantity must be at least
/// what was issued on any of its requests plus the kitchen part (owner decision: received-but-unissued goods are reported,
/// not part of the minimum), below the current quantity, and - after the purchase order was cancelled - no more than the
/// kitchen part + the store part + what the purchase side holds (409 <c>Extra.ReduceInvalid</c>, minimum and maximum in
/// Args). The kitchen part stays; the goods already received for the purchase part are kept first, then the store part, and
/// the purchase still to arrive takes the rest. Both sides' live requests are lowered to their new part (never raised,
/// never below issued; fully issued → Closed; nothing left → cancelled, links superseded); a request holding received goods
/// is lowered, not cancelled, unless the new quantity leaves it nothing. The order line follows (R3's rule). A purchase order
/// keeps its quantity in Inventory - its later receipt is capped at what the purchase side still lacks (F1).
/// </summary>
internal sealed class ReduceProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<ReduceProductionExtraCommand>
{
    public async Task<Result> HandleAsync(ReduceProductionExtraCommand command, CancellationToken ct = default)
    {
        Guid? kitchenId = await db.ProductionExtras.AsNoTracking().ApplyKitchenScope(kitchenContext)
            .Where(e => e.Id == command.Id).Select(e => (Guid?)e.KitchenId).FirstOrDefaultAsync(ct);
        if (kitchenId is not { } kitchen)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, kitchen, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchen, ct);
        ProductionExtra? extra = await ExtraLock.LockAsync(db, command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        if (extra.Status != ExtraStatus.Approved)
        {
            return Result.Failure(ExtraErrors.NotApproved);
        }

        ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
        if (!order.IsOpen)
        {
            return Result.Failure(ExtraErrors.OrderNotOpen);
        }

        ProductRef? product = (await products.GetAsync([extra.ProductId], ct)).FirstOrDefault();
        if (product is { AllowsFractions: false } && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return Result.Failure(ExtraErrors.FractionNotAllowed);
        }

        // KXF-1: what the extra's requests hold, from the requests themselves (H1). Minimum = issued (every request, F3) +
        // the kitchen part (owner decision: received-but-unissued goods are not part of it). After the purchase order was
        // cancelled nothing more can arrive, so the maximum is the kitchen part + the store part + what the purchase side
        // already holds (F6).
        ExtraRequests.Outstanding outstanding = await ExtraRequests.OutstandingAsync(db, extra.Id, ct);
        decimal minimum = outstanding.Issued + extra.FromKitchenQty;
        decimal step = product is { AllowsFractions: false } ? 1m : 0.001m;
        decimal maximum = extra.Quantity - step;
        bool purchaseCancelled = extra.SourceStatus == ExtraSourceStatus.PurchaseCancelled && extra.PurchaseOrderId is null;
        if (purchaseCancelled)
        {
            maximum = Math.Min(maximum, extra.FromKitchenQty + extra.FromStoreQty + outstanding.Purchase.Committed);
        }

        if (command.Quantity < minimum || command.Quantity > maximum)
        {
            return Result.Failure(ExtraErrors.ReduceInvalid(minimum, maximum));
        }

        // The goods already received for the purchase part are in the store and requested - kept first; then the store part;
        // the purchase part still to arrive takes the rest.
        decimal remaining = command.Quantity - extra.FromKitchenQty;
        decimal purchaseHeld = Math.Min(outstanding.Purchase.Committed, Math.Max(outstanding.Purchase.Issued, remaining - outstanding.Store.Issued));
        decimal store = Math.Max(outstanding.Store.Issued, Math.Min(extra.FromStoreQty, remaining - purchaseHeld));
        decimal purchase = remaining - store;
        decimal purchaseToArrive = purchase - purchaseHeld;
        if (purchaseToArrive < 0 || purchaseCancelled && purchaseToArrive > 0)
        {
            return Result.Failure(ExtraErrors.ReduceInvalid(minimum, maximum));
        }

        decimal old = extra.Quantity;
        IReadOnlyList<string> storeTouched = await ExtraDocuments.LowerSideAsync(db, outstanding.Store, store, ct);
        IReadOnlyList<string> purchaseTouched = await ExtraDocuments.LowerSideAsync(db, outstanding.Purchase, purchaseHeld, ct);
        // KXF-2 (H2): a side that now needs nothing more stops waiting on its Rejected/Cancelled requests.
        if (store <= outstanding.Store.Committed)
        {
            await ExtraDocuments.SupersedeDeadLinksAsync(db, extra.Id, purchaseSide: false, ct);
        }

        if (purchase <= outstanding.Purchase.Committed)
        {
            await ExtraDocuments.SupersedeDeadLinksAsync(db, extra.Id, purchaseSide: true, ct);
        }

        await ExtraDocuments.RemoveOrShrinkLineAsync(db, extra, command.Quantity, "خُفّضت المادة الإضافية", ct);
        string touched = storeTouched.Count + purchaseTouched.Count == 0 ? "" : $" (الطلبات: {string.Join("، ", storeTouched.Concat(purchaseTouched))})";
        Result reduceResult = extra.Reduce(command.Quantity, extra.FromKitchenQty, store, purchase,
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"خُفّضت من {old:0.###} إلى {command.Quantity:0.###}{touched}: {command.Note!.Trim()}"), timeProvider.GetUtcNow().UtcDateTime);
        if (reduceResult.IsFailure)
        {
            return reduceResult.Error;
        }

        order.MarkLinesChanged();

        await db.SaveChangesAsync(ct);
        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchen, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
