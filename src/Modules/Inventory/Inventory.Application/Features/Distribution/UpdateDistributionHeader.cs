using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class UpdateDistributionHeaderValidator : AbstractValidator<UpdateDistributionHeaderCommand>
{
    public UpdateDistributionHeaderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateDistributionHeaderHandler(InventoryDbContext db, IWarehouseContext warehouseContext, IBeneficiaryDirectory beneficiaryDirectory)
    : ICommandHandler<UpdateDistributionHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdateDistributionHeaderCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
        }

        if (command.WarehouseId != distribution.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
            if (newScope.IsFailure)
            {
                return Result.Failure(newScope.Error);
            }
        }

        // split-sup-ben Phase 4: Beneficiary now lives in its own module/schema - existence is
        // checked through IBeneficiaryDirectory rather than a direct db.Beneficiaries query.
        if ((await beneficiaryDirectory.GetAsync([command.BeneficiaryId], ct)).Count == 0)
        {
            return Result.Failure(DistributionErrors.BeneficiaryNotFound);
        }

        distribution.UpdateHeader(command.BeneficiaryId, command.WarehouseId, command.DistributionDate, command.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
