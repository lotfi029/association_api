using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class EditProductionExtraValidator : AbstractValidator<EditProductionExtraCommand>
{
    public EditProductionExtraValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية يجب أن تكون أكبر من صفر.");
        ExtraInputRules.Add(this, c => c.Kind, c => c.ReasonCategory, c => c.ReasonText, c => c.Charge);
    }
}

/// <summary>Plan A1 (Q3): change an extra while its line has not produced it (409 <c>Extra.AlreadyProduced</c> after). The extra
/// ingredient row is replaced (the K4 configuration-row exception); more takes the missing quantity from the line's warehouse, less
/// releases the surplus to the store's shared stock; readiness runs. A missing optional field keeps the extra's current value.
/// Lock order: kitchen row → readiness lock → writes.</summary>
internal sealed class EditProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<EditProductionExtraCommand>
{
    public async Task<Result> HandleAsync(EditProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (extra is null)
        {
            return ExtraErrors.NotFound;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == extra.ProductionLineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        if (!extra.IsOpen)
        {
            return ExtraErrors.NotOpen;
        }

        if (ExtraRules.Produced(line))
        {
            return ExtraErrors.AlreadyProduced;
        }

        KitchenItemRef? item = (await stock.GetItemsAsync([extra.ProductId], ct)).FirstOrDefault();
        if (item is { AllowsFractions: false } && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return ExtraErrors.FractionNotAllowed;
        }

        ExtraKind kind = EnumInput.TryParseDefined(command.Kind, out ExtraKind k) ? k : extra.Kind;
        ExtraReason reason = EnumInput.TryParseDefined(command.ReasonCategory, out ExtraReason r) ? r : extra.ReasonCategory;
        ExtraCharge charge = EnumInput.TryParseDefined(command.Charge, out ExtraCharge c) ? c : extra.Charge;
        decimal before = extra.Quantity;
        string note = $"عُدّلت الكمية من {LineStock.Fmt(before)} إلى {LineStock.Fmt(command.Quantity)}";
        Result edited = extra.Edit(command.Quantity, kind, reason, command.ReasonText, charge, note);
        if (edited.IsFailure)
        {
            return edited;
        }

        ExtraRules.Valuation value = await ExtraRules.ValueAsync(stock, extra.ProductId, command.Quantity, ct);
        Result split = extra.SetSplit(0, command.Quantity, 0, value.UnitValue, value.Value);
        if (split.IsFailure)
        {
            return split;
        }

        if (extra.ProductionLineIngredientId is { } rowId)
        {
            await db.ProductionLineIngredients.Where(i => i.Id == rowId).ExecuteDeleteAsync(ct);
        }

        Result applied = ExtraRules.Apply(db, extra, line);
        if (applied.IsFailure)
        {
            return applied;
        }

        await db.SaveChangesAsync(ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        if (command.Quantity > before)
        {
            Result taken = await ExtraRules.TakeFromLineWarehouseAsync(db, stock, purchaseOrders, line, extra.Id, now, ct);
            if (taken.IsFailure)
            {
                return taken;
            }
        }
        else if (command.Quantity < before)
        {
            await ExtraRules.ReleaseSurplusAsync(db, stock, line, extra.ProductId, extra.Id, now, ct);
            await db.SaveChangesAsync(ct);
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
