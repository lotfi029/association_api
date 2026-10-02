using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenIssues;

internal sealed class GetKitchenIssuesValidator : AbstractValidator<GetKitchenIssuesQuery>
{
    public GetKitchenIssuesValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<KitchenIssueStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid kitchen issue status.");
}

internal sealed class GetKitchenIssuesHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetKitchenIssuesQuery, IReadOnlyList<KitchenIssueSummary>>
{
    public async Task<Result<IReadOnlyList<KitchenIssueSummary>>> HandleAsync(GetKitchenIssuesQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenIssue> issues = db.KitchenIssues.ApplyWarehouseScope(warehouseContext);

        if (query.WarehouseId is { } warehouseId)
        {
            issues = issues.Where(i => i.WarehouseId == warehouseId);
        }

        if (query.KitchenId is { } kitchenId)
        {
            issues = issues.Where(i => i.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out KitchenIssueStatus status))
        {
            issues = issues.Where(i => i.Status == status);
        }

        PagedList<KitchenIssueSummary> summaries = await issues
            .OrderByDescending(i => i.Number).ThenBy(i => i.Id)
            .Select(i => new KitchenIssueSummary(i.Id, i.Number, i.WarehouseId, i.KitchenId, i.RequestId, i.Status.ToString(), i.IssuedByEmployeeId))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<KitchenIssueSummary>>(summaries);
    }
}

internal sealed class GetKitchenIssueHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetKitchenIssueQuery, KitchenIssueDetail>
{
    public async Task<Result<KitchenIssueDetail>> HandleAsync(GetKitchenIssueQuery query, CancellationToken ct = default)
    {
        KitchenIssue? issue = await db.KitchenIssues.FirstOrDefaultAsync(i => i.Id == query.Id, ct);
        if (issue is null)
        {
            return Result.Failure<KitchenIssueDetail>(KitchenIssueErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, issue.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<KitchenIssueDetail>(scope.Error);
        }

        List<KitchenIssueItemDetail> items = await db.KitchenIssueItems
            .Where(i => i.IssueId == issue.Id)
            .Select(i => new KitchenIssueItemDetail(i.Id, i.ProductId, i.BatchId, i.Quantity, i.IsBatchOverridden))
            .ToListAsync(ct);

        return Result.Success(new KitchenIssueDetail(
            issue.Id, issue.Number, issue.WarehouseId, issue.KitchenId, issue.RequestId, issue.Status.ToString(),
            issue.IssuedByEmployeeId, issue.CancelReason, items));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetKitchenIssuesPagingValidator : AbstractValidator<GetKitchenIssuesQuery>
{
    public GetKitchenIssuesPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
