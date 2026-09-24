using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.WriteOffs;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.WriteOffs;

internal sealed class AddMaterialWriteOffLineValidator : AbstractValidator<AddMaterialWriteOffLineCommand>
{
    public AddMaterialWriteOffLineValidator()
    {
        RuleFor(c => c.WriteOffId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.SourceBatchId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
    }
}

/// <summary>Kitchen.MaterialWriteOffs.Create (line management is part of editing a Draft, N8's own
/// asymmetry). Each line names one exact <c>KitchenStock</c> row - existence is checked here;
/// sufficiency is Confirm's own job (a conditional decrement, since state can drift between adding
/// a line and confirming).</summary>
internal sealed class AddMaterialWriteOffLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<AddMaterialWriteOffLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddMaterialWriteOffLineCommand command, CancellationToken ct = default)
    {
        MaterialWriteOff? writeOff = await db.MaterialWriteOffs.FirstOrDefaultAsync(w => w.Id == command.WriteOffId, ct);
        if (writeOff is null)
        {
            return Result.Failure<Guid>(MaterialWriteOffErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, writeOff.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (writeOff.Status != DocumentStatus.Draft)
        {
            return Result.Failure<Guid>(MaterialWriteOffErrors.NotDraft);
        }

        bool stockRowExists = await db.KitchenStock.AnyAsync(s =>
            s.KitchenId == writeOff.KitchenId && s.ProductId == command.ProductId
            && s.SourceBatchId == command.SourceBatchId && s.WarehouseId == command.WarehouseId, ct);
        if (!stockRowExists)
        {
            return Result.Failure<Guid>(MaterialWriteOffErrors.StockRowNotFound);
        }

        var line = MaterialWriteOffLine.Create(writeOff.Id, command.ProductId, command.SourceBatchId, command.WarehouseId, command.Quantity);
        db.MaterialWriteOffLines.Add(line);

        writeOff.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}
