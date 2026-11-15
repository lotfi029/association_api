using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class RequestLineMaterialsValidator : AbstractValidator<RequestLineMaterialsCommand>
{
    public RequestLineMaterialsValidator()
    {
        RuleFor(c => c.SourceWarehouseId).NotEmpty().WithMessage("اختر المخزن المطلوب منه.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>SU-1..SU-4 for one line (lock order: kitchen row → readiness lock → writes).</summary>
internal sealed class RequestLineMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<RequestLineMaterialsCommand, MaterialRequestSummary>
{
    public async Task<Result<MaterialRequestSummary>> HandleAsync(RequestLineMaterialsCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        Result<MaterialRequest> request = await MaterialRequester.RequestAsync(
            db, stock, purchaseOrders, line, command.SourceWarehouseId, command.Purchase, command.RequestedDeliveryDate, command.Notes, time, ct);
        if (request.IsFailure)
        {
            return request.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return (await MaterialRequestReads.SummariesAsync(db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.Where(r => r.Id == request.Value!.Id), ct))[0];
    }
}
