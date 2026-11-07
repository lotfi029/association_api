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

/// <summary>Inventory.StockEntries.View (INV2-S6; was KitchenIssues.View). Org-wide by design - the set a Storekeeper/
/// InventoryManager picks a request from to issue against, across every kitchen (K0 disagreement
/// 7).</summary>
internal sealed class GetOpenKitchenRequestsHandler(IKitchenRequestReader requestReader)
    : IQueryHandler<GetOpenKitchenRequestsQuery, OpenKitchenRequestPage>
{
    public async Task<Result<OpenKitchenRequestPage>> HandleAsync(GetOpenKitchenRequestsQuery query, CancellationToken ct = default)
    {
        MaterialRequestPage page = await requestReader.GetOpenPageAsync(query.KitchenId, query.Page, query.PageSize, ct);

        List<OpenKitchenRequestItem> items = [.. page.Items.Select(KitchenRequestItems.From)];

        return Result.Success(new OpenKitchenRequestPage(items, page.TotalCount));
    }
}

/// <summary>KXF-6 (P7, review F4): the ONE mapping from Kitchen's request snapshot to Inventory's item - used by the list and
/// the by-id read, so both answer the same shape. Neither narrows by kitchen: both are org-wide by design (K0 disagreement
/// 7; a kitchen user holding <c>Kitchen.Store.View</c> already sees every kitchen's open requests on the list).</summary>
internal static class KitchenRequestItems
{
    public static OpenKitchenRequestItem From(MaterialRequestSnapshot r) => new(
        r.Id, r.Number, r.KitchenId, r.NeededBy, r.Status,
        [.. r.Lines.Select(l => new OpenKitchenRequestLine(l.ProductId, l.RequestedQty, l.IssuedQty))],
        r.Purpose,
        r.Extra is { } x ? new OpenKitchenRequestExtra(x.Number, x.MealNameAr, x.ReasonCategory, x.ReasonText) : null);
}
