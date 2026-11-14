using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class RequestRequestMaterialsValidator : AbstractValidator<RequestRequestMaterialsCommand>
{
    public RequestRequestMaterialsValidator()
    {
        RuleFor(c => c.SourceWarehouseId).NotEmpty().WithMessage("اختر المخزن المطلوب منه.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>SU-1..SU-4 for every approved open line of a request (one material request per line that needs something; the
/// lines are planned in approval order, each after the previous one's request is saved, so nothing is asked twice).</summary>
internal sealed class RequestRequestMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<RequestRequestMaterialsCommand, IReadOnlyList<MaterialRequestSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialRequestSummary>>> HandleAsync(RequestRequestMaterialsCommand command, CancellationToken ct = default)
    {
        ProductionRequest? header = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.RequestId, ct);
        if (header is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, header.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, header.KitchenId, ct);
        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.RequestId == header.Id && l.ApprovedAtUtc != null
                && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.ApprovedAtUtc).ThenBy(l => l.Id).ToListAsync(ct);
        List<Guid> created = [];
        foreach (ProductionLine line in lines)
        {
            Result<MaterialRequest> request = await MaterialRequester.RequestAsync(
                db, stock, purchaseOrders, line, command.SourceWarehouseId, command.Purchase, command.RequestedDeliveryDate, command.Notes, time, ct);
            if (request.IsSuccess)
            {
                created.Add(request.Value!.Id);
                await db.SaveChangesAsync(ct);
            }
            else if (request.Error.Code != SupplyErrors.NothingToRequest.Code)
            {
                return request.Error;
            }
        }

        if (created.Count == 0)
        {
            return SupplyErrors.NothingToRequest;
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, header.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success(await MaterialRequestReads.SummariesAsync(db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.Where(r => created.Contains(r.Id)), ct));
    }
}
