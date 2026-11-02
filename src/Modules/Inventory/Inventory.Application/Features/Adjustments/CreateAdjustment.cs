using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class CreateAdjustmentValidator : AbstractValidator<CreateAdjustmentCommand>
{
    public CreateAdjustmentValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined<AdjustmentReason>(r, out _)).WithMessage("Reason must be a valid adjustment reason.");

        // INV-FIX-4/M4: TransitLoss is a system-generated reason (ReceiveTransferHandler's own
        // shortfall record, H3) - it must never be selectable by hand, or a caller could create a
        // zero-authorization-trail "loss" adjustment that reads identically to a real one.
        RuleFor(c => c.Reason)
            .Must(r => !EnumInput.TryParseDefined(r, out AdjustmentReason reason) || reason != AdjustmentReason.TransitLoss)
            .WithMessage("Reason 'TransitLoss' is system-generated and cannot be selected manually.");

        RuleFor(c => c.ReasonText).MaximumLength(500);
    }
}

/// <summary>Inventory.Adjustments.Create. FR-ADJ-002: <c>Other</c> requires free text.</summary>
internal sealed class CreateAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<CreateAdjustmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateAdjustmentCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.Adjustments.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // INV-FIX-7/R4: parsed the same way the validator checked it (case-insensitive,
        // EnumInput.TryParseDefined), not a case-sensitive Enum.Parse.
        if (!EnumInput.TryParseDefined(command.Reason, out AdjustmentReason reason))
        {
            return Result.Failure<Guid>(Error.Unexpected($"'{command.Reason}' is not a valid AdjustmentReason despite validation."));
        }

        if (reason == AdjustmentReason.Other && string.IsNullOrWhiteSpace(command.ReasonText))
        {
            return Result.Failure<Guid>(AdjustmentErrors.ReasonTextRequired);
        }

        string number = await DocumentNumbering.NextAsync(db, "adj_number_seq", "ADJ", 6, ct);
        var createdByEmployeeId = Guid.Parse(currentUser.UserId!);

        Result<Domain.Adjustments.StockAdjustment> adjustmentResult = Domain.Adjustments.StockAdjustment.Create(
            number, command.WarehouseId, command.AdjustmentDate, reason, command.ReasonText, createdByEmployeeId).AddTo(db.StockAdjustments);
        if (adjustmentResult.IsFailure)
        {
            return adjustmentResult.Error;
        }

        Domain.Adjustments.StockAdjustment adjustment = adjustmentResult.Value!;

        await db.SaveChangesAsync(ct);
        return Result.Success(adjustment.Id);
    }
}
