using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Deliveries;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Deliveries;

internal sealed class GetKitchenDeliveriesValidator : AbstractValidator<GetKitchenDeliveriesQuery>
{
    public GetKitchenDeliveriesValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<KitchenDeliveryStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid delivery status.");
}

internal sealed class GetKitchenDeliveriesHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetKitchenDeliveriesQuery, IReadOnlyList<KitchenDeliverySummary>>
{
    public async Task<Result<IReadOnlyList<KitchenDeliverySummary>>> HandleAsync(GetKitchenDeliveriesQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenDelivery> deliveries = db.KitchenDeliveries.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            deliveries = deliveries.Where(d => d.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out KitchenDeliveryStatus status))
        {
            deliveries = deliveries.Where(d => d.Status == status);
        }

        PagedList<KitchenDeliverySummary> summaries = await deliveries
            .OrderByDescending(d => d.Number).ThenBy(d => d.Id)
            .Select(d => new KitchenDeliverySummary(d.Id, d.Number, d.KitchenId, d.WarehouseId, d.SourceIssueNumber, d.RequestId, d.Status.ToString()))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<KitchenDeliverySummary>>(summaries);
    }
}

internal sealed class GetKitchenDeliveryHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetKitchenDeliveryQuery, KitchenDeliveryDetail>
{
    public async Task<Result<KitchenDeliveryDetail>> HandleAsync(GetKitchenDeliveryQuery query, CancellationToken ct = default)
    {
        KitchenDelivery? delivery = await db.KitchenDeliveries.FirstOrDefaultAsync(d => d.Id == query.Id, ct);
        if (delivery is null)
        {
            return Result.Failure<KitchenDeliveryDetail>(DeliveryErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, delivery.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<KitchenDeliveryDetail>(scope.Error);
        }

        List<KitchenDeliveryLineDetail> lines = await db.KitchenDeliveryLines
            .Where(l => l.DeliveryId == delivery.Id)
            .Select(l => new KitchenDeliveryLineDetail(l.Id, l.ProductId, l.SourceBatchId, l.BatchNumber, l.ExpiryDate, l.UnitValue, l.IssuedQty, l.ReceivedQty))
            .ToListAsync(ct);
        if (!currentUser.HasPermission(KitchenPermissions.Costing.View))
        {
            lines = [.. lines.Select(l => l with { UnitValue = null })]; // FIX-2 (D2)
        }

        return Result.Success(new KitchenDeliveryDetail(
            delivery.Id, delivery.Number, delivery.KitchenId, delivery.WarehouseId, delivery.SourceIssueNumber, delivery.RequestId,
            delivery.Status.ToString(), delivery.DiscrepancyReason, delivery.HandlerNote, lines));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetKitchenDeliveriesPagingValidator : AbstractValidator<GetKitchenDeliveriesQuery>
{
    public GetKitchenDeliveriesPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
