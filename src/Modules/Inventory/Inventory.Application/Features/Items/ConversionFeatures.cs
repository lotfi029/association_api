using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Items;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Inventory.Application.Features.Items;

internal sealed class GetUomConversionsHandler(InventoryDbContext db) : IQueryHandler<GetUomConversionsQuery, IReadOnlyList<UomConversionItem>>
{
    public async Task<Result<IReadOnlyList<UomConversionItem>>> HandleAsync(GetUomConversionsQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<UomConversionItem>>(await db.UomConversions.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.FromUomId).ThenBy(c => c.ToUomId)
            .Select(c => new UomConversionItem(c.Id, c.FromUomId, c.ToUomId, c.Factor)).ToListAsync(ct));
}

internal sealed class CreateUomConversionValidator : AbstractValidator<CreateUomConversionCommand>
{
    public CreateUomConversionValidator()
    {
        RuleFor(c => c.Factor).GreaterThan(0).WithMessage("المعامل يجب أن يكون أكبر من صفر.").PrecisionScale(28, 10, true);
        RuleFor(c => c.ToUomId).NotEqual(c => c.FromUomId).WithMessage("التحويل بين وحدتين مختلفتين.");
    }
}

/// <summary>One row per unit pair in either direction (UomConversion.Duplicate); the expression index
/// UX_UomConversions_Pair is the backstop for a race.</summary>
internal sealed class CreateUomConversionHandler(InventoryDbContext db) : ICommandHandler<CreateUomConversionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateUomConversionCommand command, CancellationToken ct = default)
    {
        int units = await db.UnitsOfMeasure.CountAsync(u => (u.Id == command.FromUomId || u.Id == command.ToUomId) && u.IsActive, ct);
        if (units != 2)
        {
            return Result.Failure<Guid>(ItemErrors.UomNotFound);
        }

        if (await db.UomConversions.AnyAsync(c => c.IsActive && (c.FromUomId == command.FromUomId && c.ToUomId == command.ToUomId
                || c.FromUomId == command.ToUomId && c.ToUomId == command.FromUomId), ct))
        {
            return Result.Failure<Guid>(ItemErrors.ConversionDuplicate);
        }

        Result<UomConversion> created = UomConversion.Create(command.FromUomId, command.ToUomId, command.Factor).AddTo(db.UomConversions);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure<Guid>(ItemErrors.ConversionDuplicate);
        }

        return Result.Success(created.Value!.Id);
    }
}

internal sealed class UpdateUomConversionValidator : AbstractValidator<UpdateUomConversionCommand>
{
    public UpdateUomConversionValidator() =>
        RuleFor(c => c.Factor).GreaterThan(0).WithMessage("المعامل يجب أن يكون أكبر من صفر.").PrecisionScale(28, 10, true);
}

/// <summary>A new factor affects new lines only: each line keeps the factor it used.</summary>
internal sealed class UpdateUomConversionHandler(InventoryDbContext db) : ICommandHandler<UpdateUomConversionCommand>
{
    public async Task<Result> HandleAsync(UpdateUomConversionCommand command, CancellationToken ct = default)
    {
        UomConversion? row = await db.UomConversions.FirstOrDefaultAsync(c => c.Id == command.Id && c.IsActive, ct);
        if (row is null)
        {
            return ItemErrors.ConversionNotFound;
        }

        Result set = row.SetFactor(command.Factor);
        if (set.IsFailure)
        {
            return set;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>BR-007 exception (recorded, like an item conversion): a global conversion is configuration; every line
/// keeps the factor it used, so removing it rewrites no history.</summary>
internal sealed class DeleteUomConversionHandler(InventoryDbContext db) : ICommandHandler<DeleteUomConversionCommand>
{
    public async Task<Result> HandleAsync(DeleteUomConversionCommand command, CancellationToken ct = default)
    {
        UomConversion? row = await db.UomConversions.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (row is null)
        {
            return ItemErrors.ConversionNotFound;
        }

        db.UomConversions.Remove(row);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
