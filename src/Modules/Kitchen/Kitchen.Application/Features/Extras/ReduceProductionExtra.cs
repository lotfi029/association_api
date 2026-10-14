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
/// KX (C5, R2): <c>Kitchen.Extras.Cancel</c> - lower an APPROVED extra (typically after its purchase order was cancelled or
/// the sponsor changed their mind). The new quantity must be at least what was issued plus the part taken from the kitchen's
/// own stock, and below the current quantity (409 <c>Extra.ReduceInvalid</c>, the minimum in Args). The kitchen part stays;
/// the store part shrinks first-kept (<c>min(store part, what is left)</c>) and the purchase part takes the rest; the store
/// request asks for <c>max(issued, new store part)</c> (closed when fully issued, cancelled when nothing is left - R2); the
/// order line follows (R3's rule). A purchase order keeps its quantity in Inventory - its later receipt is capped at what the
/// extra still needs.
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

        decimal issued = await ExtraDocuments.IssuedAsync(db, extra.Id, ct);
        decimal minimum = issued + extra.FromKitchenQty;
        if (command.Quantity < minimum || command.Quantity >= extra.Quantity)
        {
            return Result.Failure(ExtraErrors.ReduceInvalid(minimum));
        }

        ProductRef? product = (await products.GetAsync([extra.ProductId], ct)).FirstOrDefault();
        if (product is { AllowsFractions: false } && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return Result.Failure(ExtraErrors.FractionNotAllowed);
        }

        decimal old = extra.Quantity;
        decimal remaining = command.Quantity - extra.FromKitchenQty;
        decimal store = Math.Min(extra.FromStoreQty, remaining);
        decimal purchase = remaining - store;

        await ExtraDocuments.LowerStoreRequestAsync(db, extra, store, ct);
        await ExtraDocuments.RemoveOrShrinkLineAsync(db, extra, command.Quantity, "خُفّضت المادة الإضافية", ct);
        extra.Reduce(command.Quantity, extra.FromKitchenQty, store, purchase,
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"خُفّضت من {old:0.###} إلى {command.Quantity:0.###}: {command.Note!.Trim()}"));
        order.MarkLinesChanged();

        await db.SaveChangesAsync(ct);
        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchen, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
