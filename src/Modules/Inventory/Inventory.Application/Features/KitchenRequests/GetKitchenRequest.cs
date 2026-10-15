using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.KitchenRequests;
using Inventory.Domain.Errors;
using Kitchen.Contracts;
using SharedKernel;

namespace Inventory.Application.Features.KitchenRequests;

internal sealed class GetKitchenRequestValidator : AbstractValidator<GetKitchenRequestQuery>
{
    public GetKitchenRequestValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>KXF-6 (P7). <c>Inventory.KitchenIssues.View</c> or <c>Kitchen.Store.View</c>, the list's gate. Reads through
/// Kitchen's own contract reader (never Kitchen's tables) and maps with the list's <see cref="KitchenRequestItems"/>; the
/// same org-wide scope as the list. A Kitchen Draft is not Inventory's to see yet, so it reads as not found (404).</summary>
internal sealed class GetKitchenRequestHandler(IKitchenRequestReader requestReader)
    : IQueryHandler<GetKitchenRequestQuery, OpenKitchenRequestItem>
{
    public async Task<Result<OpenKitchenRequestItem>> HandleAsync(GetKitchenRequestQuery query, CancellationToken ct = default)
    {
        MaterialRequestSnapshot? request = (await requestReader.GetAsync([query.Id], ct)).FirstOrDefault();
        return request is null || request.Status == "Draft"
            ? Result.Failure<OpenKitchenRequestItem>(KitchenIssueErrors.KitchenRequestNotFound)
            : Result.Success(KitchenRequestItems.From(request));
    }
}
