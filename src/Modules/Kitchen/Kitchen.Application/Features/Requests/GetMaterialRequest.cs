using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class GetMaterialRequestValidator : AbstractValidator<GetMaterialRequestQuery>
{
    public GetMaterialRequestValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.View. Kitchen-scoped by chaining
/// <c>ApplyKitchenScope(...).Where(id == ...)</c> directly - a by-id READ path, matching N6's own
/// "read paths chain ApplyScope(...).Where(id == ...) directly" precedent (never
/// <c>KitchenScopeGuard</c>, which is for write paths).</summary>
internal sealed class GetMaterialRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialRequestQuery, MaterialRequestDetail>
{
    public async Task<Result<MaterialRequestDetail>> HandleAsync(GetMaterialRequestQuery query, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (request is null)
        {
            return Result.Failure<MaterialRequestDetail>(RequestErrors.NotFound);
        }

        List<MaterialRequestLineItem> lines = await db.MaterialRequestLines
            .Where(l => l.RequestId == query.Id)
            .OrderBy(l => l.ProductId)
            .Select(l => new MaterialRequestLineItem(l.Id, l.ProductId, l.RequestedQty, l.IssuedQty))
            .ToListAsync(ct);

        // KXF-4 (N2): an extra's request carries its purpose and the extra's number, meal and reason.
        IReadOnlyDictionary<Guid, MaterialRequestExtraInfo> labels = await ExtraRequestLabels.GetAsync(db, [request.SourceExtraId], ct);
        return Result.Success(new MaterialRequestDetail(
            request.Id, request.Number, request.KitchenId, request.NeededBy, request.Status.ToString(),
            request.RejectReason, request.SourcePlanId, lines,
            ExtraRequestLabels.Purpose(request.Purpose), ExtraRequestLabels.For(labels, request.Purpose, request.SourceExtraId)));
    }
}
