using BuildingBlocks;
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

internal sealed class GetMaterialWriteOffsValidator : AbstractValidator<GetMaterialWriteOffsQuery>
{
    public GetMaterialWriteOffsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<DocumentStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid document status.");
}

internal sealed class GetMaterialWriteOffsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialWriteOffsQuery, IReadOnlyList<MaterialWriteOffSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialWriteOffSummary>>> HandleAsync(GetMaterialWriteOffsQuery query, CancellationToken ct = default)
    {
        IQueryable<MaterialWriteOff> writeOffs = db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            writeOffs = writeOffs.Where(w => w.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out DocumentStatus status))
        {
            writeOffs = writeOffs.Where(w => w.Status == status);
        }

        List<MaterialWriteOffSummary> summaries = await writeOffs
            .OrderByDescending(w => w.Number).ThenBy(w => w.Id)
            .Select(w => new MaterialWriteOffSummary(w.Id, w.Number, w.KitchenId, w.Reason.ToString(), w.Status.ToString()))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MaterialWriteOffSummary>>(summaries);
    }
}

internal sealed class GetMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialWriteOffQuery, MaterialWriteOffDetail>
{
    public async Task<Result<MaterialWriteOffDetail>> HandleAsync(GetMaterialWriteOffQuery query, CancellationToken ct = default)
    {
        MaterialWriteOff? writeOff = await db.MaterialWriteOffs.FirstOrDefaultAsync(w => w.Id == query.Id, ct);
        if (writeOff is null)
        {
            return Result.Failure<MaterialWriteOffDetail>(MaterialWriteOffErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, writeOff.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MaterialWriteOffDetail>(scope.Error);
        }

        List<MaterialWriteOffLineDetail> lines = await db.MaterialWriteOffLines
            .Where(l => l.WriteOffId == writeOff.Id)
            .Select(l => new MaterialWriteOffLineDetail(l.Id, l.ProductId, l.SourceBatchId, l.WarehouseId, l.Quantity))
            .ToListAsync(ct);

        return Result.Success(new MaterialWriteOffDetail(
            writeOff.Id, writeOff.Number, writeOff.KitchenId, writeOff.Reason.ToString(), writeOff.Status.ToString(),
            writeOff.ConfirmedByEmployeeId, lines));
    }
}
