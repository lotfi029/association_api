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
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined(k, out ExtraKind _)).WithMessage("نوع الإضافة غير صالح.");
        RuleFor(c => c.ReasonCategory).Must(k => EnumInput.TryParseDefined(k, out ExtraReason _)).WithMessage("سبب الإضافة غير صالح.");
        RuleFor(c => c.ReasonText).NotEmpty().WithMessage("اكتب سبب الإضافة.").MaximumLength(500);
        RuleFor(c => c.Charge).Must(k => EnumInput.TryParseDefined(k, out ExtraCharge _)).WithMessage("جهة التحميل غير صالحة.");
    }
}

/// <summary>EX-1..EX-4 on a line: <c>KXR_</c>, valued at the V3 rate; within the limit it is approved by the system at once and
/// becomes an extra ingredient row of the line (readiness runs - the line may need more now); above it, or of unknown value, it
/// waits for <c>Kitchen.Extras.Approve</c>. Lock order: kitchen row → readiness lock → writes.</summary>
internal sealed class CreateProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders,
    IKitchenExtraSettingsReader settings, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated>
{
    public async Task<Result<ProductionExtraCreated>> HandleAsync(CreateProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        if (!line.IsApproved)
        {
            return line.IsOpen ? LineErrors.NotApproved : LineErrors.NotOpen;
        }

        KitchenItemRef? item = (await stock.GetItemsAsync([command.ItemId], ct)).FirstOrDefault();
        if (item is null || !item.IsActive || item.IsTemplate)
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

        EnumInput.TryParseDefined(command.Kind, out ExtraKind kind);
        EnumInput.TryParseDefined(command.ReasonCategory, out ExtraReason reason);
        EnumInput.TryParseDefined(command.Charge, out ExtraCharge charge);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Result<ProductionExtra> created = ProductionExtra.Create(
            await DocumentNumbering.NextAsync(db, "kxr_number_seq", "KXR", 6, ct), line.KitchenId, line.OperationalPlanId, line.Id, line.MealId, command.ItemId,
            kind, command.Quantity, reason, command.ReasonText, charge, me, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProductionExtra extra = created.Value!;
        extra.StampSeason(line.SeasonId);
        ExtraRules.Valuation value = await ExtraRules.ValueAsync(stock, settings, line, command.ItemId, command.Quantity, ct);
        Result split = extra.SetSplit(0, command.Quantity, 0, value.UnitValue, value.Value, value.ApprovalRequired);
        if (split.IsFailure)
        {
            return split.Error;
        }

        db.ProductionExtras.Add(extra);
        if (!value.ApprovalRequired)
        {
            Result approved = extra.ApproveWithinLimit(now);
            Result applied = approved.IsSuccess ? ExtraRules.Apply(db, extra, line) : approved;
            if (applied.IsFailure)
            {
                return applied.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return new ProductionExtraCreated(extra.Id, extra.Number, extra.Status.ToString());
    }
}
