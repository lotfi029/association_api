using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Returns;

internal sealed class CreateReturnValidator : AbstractValidator<CreateReturnCommand>
{
    public CreateReturnValidator()
    {
        RuleFor(c => c.Direction).Must(d => Enum.TryParse<ReturnDirection>(d, out _)).WithMessage("Direction must be a valid return direction.");
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Returns.Create. FR-RET-001: exactly one of Beneficiary/Supplier, matching
/// Direction.</summary>
internal sealed class CreateReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser) : ICommandHandler<CreateReturnCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateReturnCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        ReturnDirection direction = Enum.Parse<ReturnDirection>(command.Direction);

        if (direction == ReturnDirection.FromBeneficiary)
        {
            if (command.BeneficiaryId is not { } beneficiaryId || !await db.Beneficiaries.AnyAsync(b => b.Id == beneficiaryId, ct))
            {
                return Result.Failure<Guid>(ReturnErrors.BeneficiaryNotFound);
            }
        }
        else
        {
            if (command.SupplierId is not { } supplierId || !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            {
                return Result.Failure<Guid>(ReturnErrors.SupplierNotFound);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "ret_number_seq", "RET", 6, ct);
        var performedByEmployeeId = Guid.Parse(currentUser.UserId!);

        var stockReturn = StockReturn.Create(
            number, direction, command.BeneficiaryId, command.SupplierId, command.WarehouseId, command.ReturnDate,
            command.Reason, performedByEmployeeId, command.SourceDistributionId, command.Notes);

        db.StockReturns.Add(stockReturn);
        await db.SaveChangesAsync(ct);
        return Result.Success(stockReturn.Id);
    }
}
