using BuildingBlocks;
using BuildingBlocks.Messaging;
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
        RuleFor(c => c.Reason).Must(r => Enum.TryParse<AdjustmentReason>(r, out _)).WithMessage("Reason must be a valid adjustment reason.");
        RuleFor(c => c.ReasonText).MaximumLength(500);
    }
}

/// <summary>Inventory.Adjustments.Create. FR-ADJ-002: <c>Other</c> requires free text.</summary>
internal sealed class CreateAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<CreateAdjustmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateAdjustmentCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        AdjustmentReason reason = Enum.Parse<AdjustmentReason>(command.Reason);
        if (reason == AdjustmentReason.Other && string.IsNullOrWhiteSpace(command.ReasonText))
        {
            return Result.Failure<Guid>(AdjustmentErrors.ReasonTextRequired);
        }

        string number = await DocumentNumbering.NextAsync(db, "adj_number_seq", "ADJ", 6, ct);
        var createdByEmployeeId = Guid.Parse(currentUser.UserId!);

        var adjustment = Domain.Adjustments.StockAdjustment.Create(
            number, command.WarehouseId, command.AdjustmentDate, reason, command.ReasonText, createdByEmployeeId);

        db.StockAdjustments.Add(adjustment);
        await db.SaveChangesAsync(ct);
        return Result.Success(adjustment.Id);
    }
}
