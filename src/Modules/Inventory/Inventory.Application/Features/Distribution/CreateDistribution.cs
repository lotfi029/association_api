using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class CreateDistributionValidator : AbstractValidator<CreateDistributionCommand>
{
    public CreateDistributionValidator()
    {
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Distributions.Create. FR-DST-001: header only, Draft - lines are added
/// separately. <c>IssuedByEmployeeId</c> is the caller, never a request field.</summary>
internal sealed class CreateDistributionHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IBeneficiaryDirectory beneficiaryDirectory)
    : ICommandHandler<CreateDistributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDistributionCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // split-sup-ben Phase 4: Beneficiary now lives in its own module/schema - existence is
        // checked through IBeneficiaryDirectory rather than a direct db.Beneficiaries query.
        if ((await beneficiaryDirectory.GetAsync([command.BeneficiaryId], ct)).Count == 0)
        {
            return Result.Failure<Guid>(DistributionErrors.BeneficiaryNotFound);
        }

        string number = await DocumentNumbering.NextAsync(db, "dst_number_seq", "DST", 6, ct);
        var issuedByEmployeeId = Guid.Parse(currentUser.UserId!);

        var distribution = Domain.Distribution.Distribution.Create(
            number, command.BeneficiaryId, command.WarehouseId, command.DistributionDate, issuedByEmployeeId, command.Notes);

        db.Distributions.Add(distribution);
        await db.SaveChangesAsync(ct);
        return Result.Success(distribution.Id);
    }
}
