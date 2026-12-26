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

internal sealed class CreateProductionExtraValidator : AbstractValidator<CreateProductionExtraCommand>
{
    public CreateProductionExtraValidator()
    {
        RuleFor(c => c.LineId).NotEmpty();
        RuleFor(c => c.ItemId).NotEmpty().WithMessage("اختر الصنف.");
        RuleFor(c => c.Quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية يجب أن تكون أكبر من صفر.");
        ExtraInputRules.Add(this, c => c.Kind, c => c.ReasonCategory, c => c.ReasonText, c => c.Charge);
    }
}

/// <summary>The optional fields of create and edit: a given value must be valid; a given reason is 3..500 characters.</summary>
internal static class ExtraInputRules
{
    public static void Add<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string?>> kind, System.Linq.Expressions.Expression<Func<T, string?>> reason,
        System.Linq.Expressions.Expression<Func<T, string?>> text, System.Linq.Expressions.Expression<Func<T, string?>> charge)
    {
        v.RuleFor(kind).Must(k => string.IsNullOrWhiteSpace(k) || EnumInput.TryParseDefined(k, out ExtraKind _)).WithMessage("نوع الإضافة غير صالح.");
        v.RuleFor(reason).Must(k => string.IsNullOrWhiteSpace(k) || EnumInput.TryParseDefined(k, out ExtraReason _)).WithMessage("سبب الإضافة غير صالح.");
        v.RuleFor(text).Must(t => string.IsNullOrWhiteSpace(t) || t.Trim().Length is >= ProductionExtra.ReasonTextMin and <= ProductionExtra.ReasonTextMax)
            .WithMessage("الملاحظة من 3 إلى 500 حرف.");
        v.RuleFor(charge).Must(k => string.IsNullOrWhiteSpace(k) || EnumInput.TryParseDefined(k, out ExtraCharge _)).WithMessage("جهة التحميل غير صالحة.");
    }
}

/// <summary>Plan A1 (2026-12-05): an extra goes on its line at once - no request, no approval (EX-1, EX-4). <c>KXR_</c>, valued at the
/// store's V3 rate; it becomes an extra ingredient row of the line, the missing quantity is taken from the line's warehouse and
/// readiness runs. Allowed while the line is approved and has not produced (Q3: InProduction included).
/// Lock order: the request key → readiness lock → the line and the writes.</summary>
internal sealed class CreateProductionExtraHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders,
    ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated>
{
    public Task<Result<ProductionExtraCreated>> HandleAsync(CreateProductionExtraCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.ProductionExtra, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            null, ct);

    private async Task<Result<ProductionExtraCreated>> SaveAsync(CreateProductionExtraCommand command, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        if (!line.IsApproved)
        {
            return line.IsOpen ? LineErrors.NotApproved : LineErrors.NotOpen;
        }

        if (ExtraRules.Produced(line))
        {
            return ExtraErrors.AlreadyProduced;
        }

        KitchenItemRef? item = (await stock.GetItemsAsync([command.ItemId], ct)).FirstOrDefault();
        if (item is null || !item.IsActive)
        {
            return ExtraErrors.ProductInactive;
        }

        if (!item.AllowsFractions && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return ExtraErrors.FractionNotAllowed;
        }

        if (ExtraRules.Employee(currentUser) is not { } me)
        {
            return DomainErrors.IdRequired;
        }

        (ExtraKind kind, ExtraReason reason, ExtraCharge charge) =
            await ExtraRules.DefaultsAsync(db, line.Id, command.ItemId, command.Kind, command.ReasonCategory, command.Charge, ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Result<ProductionExtra> created = ProductionExtra.Create(
            await DocumentNumbering.NextAsync(db, "kxr_number_seq", "KXR", 6, ct), line.Id, line.MealId, command.ItemId,
            kind, command.Quantity, reason, command.ReasonText, charge, me, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProductionExtra extra = created.Value!;
        ExtraRules.Valuation value = await ExtraRules.ValueAsync(stock, line.WarehouseId, command.ItemId, command.Quantity, ct);
        Result split = extra.SetSplit(0, command.Quantity, 0, value.UnitValue, value.Value);
        if (split.IsFailure)
        {
            return split.Error;
        }

        db.ProductionExtras.Add(extra);
        Result applied = ExtraRules.Apply(db, extra, line);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);
        return new ProductionExtraCreated(extra.Id, extra.Number, extra.Status.ToString());
    }
}
