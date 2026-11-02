using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Returns;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Returns;

internal sealed class AddMaterialReturnLineValidator : AbstractValidator<AddMaterialReturnLineCommand>
{
    public AddMaterialReturnLineValidator()
    {
        RuleFor(c => c.ReturnId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.SourceBatchId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        // RV4 (KIT-L3): numeric(18,3) - 0.0004 passed GreaterThan(0), was stored as 0.000 and 500'd at confirm.
        RuleFor(c => c.Quantity).GreaterThan(0).PrecisionScale(18, 3, true).LessThanOrEqualTo(1_000_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر، بثلاث خانات عشرية على الأكثر، ولا تتجاوز مليار.");
    }
}

/// <summary>Kitchen.MaterialReturns.Create (line management is part of editing a Draft, N8's own
/// asymmetry). Existence of the named <c>KitchenStock</c> row is checked here; the row's own
/// quantity is the cap, re-verified fresh at Confirm (state can drift between adding a line and
/// confirming).</summary>
internal sealed class AddMaterialReturnLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<AddMaterialReturnLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddMaterialReturnLineCommand command, CancellationToken ct = default)
    {
        KitchenMaterialReturn? materialReturn = await db.KitchenMaterialReturns.FirstOrDefaultAsync(r => r.Id == command.ReturnId, ct);
        if (materialReturn is null)
        {
            return Result.Failure<Guid>(MaterialReturnErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, materialReturn.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (materialReturn.Status != DocumentStatus.Draft)
        {
            return Result.Failure<Guid>(MaterialReturnErrors.NotDraft);
        }

        bool stockRowExists = await db.KitchenStock.AnyAsync(s =>
            s.KitchenId == materialReturn.KitchenId && s.ProductId == command.ProductId
            && s.SourceBatchId == command.SourceBatchId && s.WarehouseId == command.WarehouseId, ct);
        if (!stockRowExists)
        {
            return Result.Failure<Guid>(MaterialReturnErrors.StockRowNotFound);
        }

        Result<KitchenMaterialReturnLine> lineResult = KitchenMaterialReturnLine.Create(materialReturn.Id, command.ProductId, command.SourceBatchId, command.WarehouseId, command.Quantity).AddTo(db.KitchenMaterialReturnLines);
        if (lineResult.IsFailure)
        {
            return lineResult.Error;
        }

        KitchenMaterialReturnLine line = lineResult.Value!;

        materialReturn.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}
