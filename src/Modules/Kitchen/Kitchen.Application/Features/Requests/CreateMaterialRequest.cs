using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class CreateMaterialRequestValidator : AbstractValidator<CreateMaterialRequestCommand>
{
    public CreateMaterialRequestValidator() => RuleFor(c => c.KitchenId).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Create. In-kitchen document, kitchen-scoped (K0 disagreement
/// 6) - the caller must be staff of the target kitchen (or hold OperateAll).</summary>
internal sealed class CreateMaterialRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CreateMaterialRequestCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMaterialRequestCommand command, CancellationToken ct = default)
    {
        Result scopeResult = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scopeResult.IsFailure)
        {
            return Result.Failure<Guid>(scopeResult.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, command.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        Result<MaterialRequest> requestResult = MaterialRequest.Create(number, command.KitchenId, command.NeededBy, sourcePlanId: null);
        if (requestResult.IsFailure)
        {
            return requestResult.Error;
        }

        MaterialRequest request = requestResult.Value!;

        db.MaterialRequests.Add(request);
        await db.SaveChangesAsync(ct);
        return Result.Success(request.Id);
    }
}
