using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class AddMaterialRequestLineValidator : AbstractValidator<AddMaterialRequestLineCommand>
{
    public AddMaterialRequestLineValidator()
    {
        RuleFor(c => c.RequestId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.RequestedQty).GreaterThan(0);
    }
}

/// <summary>Kitchen.MaterialRequests.Create (Draft authoring, K4's own plan text). H8/N6's own
/// write-path shape: fetch by id unscoped first (a line command doesn't know its own request's
/// KitchenId until then), then <see cref="KitchenScopeGuard.EnsureKitchenWritableAsync"/>, then
/// proceed - satisfying AMS0002 and the NotFound-not-Forbidden convention for an out-of-scope
/// id.</summary>
internal sealed class AddMaterialRequestLineHandler(KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory productDirectory)
    : ICommandHandler<AddMaterialRequestLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddMaterialRequestLineCommand command, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == command.RequestId, ct);
        if (request is null)
        {
            return Result.Failure<Guid>(RequestErrors.NotFound);
        }

        Result scopeResult = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scopeResult.IsFailure)
        {
            return Result.Failure<Guid>(scopeResult.Error);
        }

        if (request.Status != MaterialRequestStatus.Draft)
        {
            return Result.Failure<Guid>(RequestErrors.NotDraft);
        }

        IReadOnlyList<ProductRef> products = await productDirectory.GetAsync([command.ProductId], ct);
        if (products.Count == 0)
        {
            return Result.Failure<Guid>(RequestErrors.ProductNotFound);
        }

        if (!products[0].AllowsFractions && command.RequestedQty != Math.Truncate(command.RequestedQty))
        {
            return Result.Failure<Guid>(RequestErrors.QuantityMustBeInteger);
        }

        var line = MaterialRequestLine.Create(command.RequestId, command.ProductId, command.RequestedQty);
        db.MaterialRequestLines.Add(line);
        request.MarkLinesChanged();

        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}
