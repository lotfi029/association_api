using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

/// <summary>Kitchen.MaterialRequests.View. Kitchen-scoped via <see cref="KitchenScopeExtensions.ApplyKitchenScope(IQueryable{MaterialRequest}, IKitchenContext)"/> -
/// an explicit <see cref="GetMaterialRequestsQuery.KitchenId"/> narrows further within the
/// caller's own scope, never around it.</summary>
internal sealed class GetMaterialRequestsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialRequestsQuery, IReadOnlyList<MaterialRequestSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialRequestSummary>>> HandleAsync(GetMaterialRequestsQuery query, CancellationToken ct = default)
    {
        IQueryable<MaterialRequest> requests = db.MaterialRequests.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } kitchenId)
        {
            requests = requests.Where(r => r.KitchenId == kitchenId);
        }

        PagedList<MaterialRequestSummary> summaries = await requests
            .OrderBy(r => r.NeededBy).ThenBy(r => r.Id)
            .Select(r => new MaterialRequestSummary(r.Id, r.Number, r.KitchenId, r.NeededBy, r.Status.ToString()))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<MaterialRequestSummary>>(summaries);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetMaterialRequestsPagingValidator : AbstractValidator<GetMaterialRequestsQuery>
{
    public GetMaterialRequestsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
