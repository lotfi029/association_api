using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts.KitchenRequests;
using Kitchen.Contracts;
using SharedKernel;

namespace Inventory.Application.Features.KitchenRequests;

internal sealed class GetOpenKitchenRequestsValidator : AbstractValidator<GetOpenKitchenRequestsQuery>
{
    public GetOpenKitchenRequestsValidator() => this.ApplyPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>Inventory.KitchenIssues.View. Org-wide by design - the set a Storekeeper/
/// InventoryManager picks a request from to issue against, across every kitchen (K0 disagreement
/// 7).</summary>
internal sealed class GetOpenKitchenRequestsHandler(IKitchenRequestReader requestReader)
    : IQueryHandler<GetOpenKitchenRequestsQuery, OpenKitchenRequestPage>
{
    public async Task<Result<OpenKitchenRequestPage>> HandleAsync(GetOpenKitchenRequestsQuery query, CancellationToken ct = default)
    {
        MaterialRequestPage page = await requestReader.GetOpenPageAsync(query.KitchenId, query.Page, query.PageSize, ct);

        List<OpenKitchenRequestItem> items = [.. page.Items.Select(r => new OpenKitchenRequestItem(
            r.Id, r.Number, r.KitchenId, r.NeededBy, r.Status,
            [.. r.Lines.Select(l => new OpenKitchenRequestLine(l.ProductId, l.RequestedQty, l.IssuedQty))],
            r.Purpose,
            r.Extra is { } x ? new OpenKitchenRequestExtra(x.Number, x.MealNameAr, x.ReasonCategory, x.ReasonText) : null))];

        return Result.Success(new OpenKitchenRequestPage(items, page.TotalCount));
    }
}
