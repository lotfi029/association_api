using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Returns;

internal sealed class CreateReturnValidator : AbstractValidator<CreateReturnCommand>
{
    public CreateReturnValidator()
    {
        // INV-FIX-1/H5, refactored INV-FIX-4/M4 onto the shared EnumInput helper: Enum.TryParse
        // alone accepts any numeric string for a byte-backed enum (e.g. "99"), producing an
        // undefined ReturnDirection that the entity's own switch expression then rejects by
        // throwing - EnumInput.TryParseDefined closes that here, at the validator, with a clean
        // 400 instead.
        RuleFor(c => c.Direction)
            .Must(d => EnumInput.TryParseDefined<ReturnDirection>(d, out _))
            .WithMessage("Direction must be a valid return direction.");
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Returns.Create. FR-RET-001: exactly one of Beneficiary/Supplier, matching
/// Direction.
/// <para>
/// <b>INV-FIX-1/H5:</b> the party/direction mismatch that <see cref="StockReturn.Create"/> itself
/// still guards with a thrown <see cref="ArgumentException"/> (a genuine contract violation by a
/// caller who bypasses this handler) is now also checked HERE, first, with a clean
/// <see cref="Result"/> failure - the entity's own throw was previously the only thing standing
/// between a caller and a 500 for something a real client could trigger by hand (an extra
/// <c>supplierId</c> alongside a <c>FromBeneficiary</c> direction). <c>SourceDistributionId</c> is
/// no longer trusted blindly either: it must reference an existing, Confirmed distribution, in the
/// caller's own warehouse scope, for the SAME beneficiary and warehouse as this return - a
/// warehouse-B distribution's batches must never flow into a warehouse-A return, and a return
/// "from" a beneficiary who never received the goods must not be creatable at all.
/// </para>
/// </summary>
internal sealed class CreateReturnHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory supplierDirectory,
    IFamilyDirectory beneficiaryDirectory)
    : ICommandHandler<CreateReturnCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateReturnCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // INV-FIX-7/R4: aligned with the other five Inventory create/update handlers onto
        // EnumInput.TryParseDefined - this call site already used ignoreCase: true and so never
        // hit R4's regression, but leaving a bare Enum.Parse here would still show up in a repo-wide
        // grep for it, misreporting the fix as incomplete.
        if (!EnumInput.TryParseDefined(command.Direction, out ReturnDirection direction))
        {
            return Result.Failure<Guid>(Error.Unexpected($"'{command.Direction}' is not a valid ReturnDirection despite validation."));
        }

        if (direction == ReturnDirection.FromBeneficiary)
        {
            if (command.SupplierId is not null)
            {
                return Result.Failure<Guid>(ReturnErrors.PartyMismatch);
            }

            // BS-A4: the link guard - the beneficiary exists, is active (409 Return.BeneficiaryInactive), and no concurrent
            // delete can slip between this check and the insert.
            if (command.FamilyId is not { } beneficiaryId)
            {
                return Result.Failure<Guid>(ReturnErrors.BeneficiaryNotFound);
            }

            switch (await FamilyLinkGuard.CheckAsync(db, beneficiaryDirectory, beneficiaryId, ct))
            {
                case FamilyLinkState.NotFound:
                    return Result.Failure<Guid>(ReturnErrors.BeneficiaryNotFound);
                case FamilyLinkState.Inactive:
                    return Result.Failure<Guid>(ReturnErrors.BeneficiaryInactive);
            }
        }
        else
        {
            if (command.FamilyId is not null || command.SourceDistributionId is not null)
            {
                return Result.Failure<Guid>(ReturnErrors.PartyMismatch);
            }

            // split-sup-ben Phase 3: Supplier now lives in its own module/schema - existence is
            // checked through ISupplierDirectory rather than a direct db.Suppliers query.
            if (command.SupplierId is not { } supplierId || (await supplierDirectory.GetAsync([supplierId], ct)).Count == 0)
            {
                return Result.Failure<Guid>(ReturnErrors.SupplierNotFound);
            }
        }

        if (direction == ReturnDirection.FromBeneficiary && command.SourceDistributionId is { } sourceDistributionId)
        {
            Result sourceValidated = await ValidateSourceDistributionAsync(sourceDistributionId, command.FamilyId!.Value, command.WarehouseId, ct);
            if (sourceValidated.IsFailure)
            {
                return Result.Failure<Guid>(sourceValidated.Error);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "ret_number_seq", "RET", 6, ct);
        var performedByEmployeeId = Guid.Parse(currentUser.UserId!);

        Result<StockReturn> stockReturnResult = StockReturn.Create(
            number, direction, command.FamilyId, command.SupplierId, command.WarehouseId, command.ReturnDate,
            command.Reason, performedByEmployeeId, command.SourceDistributionId, command.Notes);
        if (stockReturnResult.IsFailure)
        {
            return stockReturnResult.Error;
        }

        StockReturn stockReturn = stockReturnResult.Value!;

        db.StockReturns.Add(stockReturn);
        await db.SaveChangesAsync(ct);
        return Result.Success(stockReturn.Id);
    }

    /// <summary>H5: existence, Confirmed status, this caller's own warehouse scope, and identity
    /// with the return's own beneficiary and warehouse - all four, since any one alone leaves a
    /// real gap (an id from a warehouse or beneficiary this return doesn't belong to).</summary>
    private async Task<Result> ValidateSourceDistributionAsync(Guid sourceDistributionId, Guid returnFamilyId, Guid returnWarehouseId, CancellationToken ct)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == sourceDistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure(ReturnErrors.SourceDistributionInvalid);
        }

        Result distributionScope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (distributionScope.IsFailure)
        {
            return Result.Failure(ReturnErrors.SourceDistributionInvalid);
        }

        bool matches = distribution.Status == Domain.Enums.DistributionStatus.Confirmed
            && distribution.FamilyId == returnFamilyId
            && distribution.WarehouseId == returnWarehouseId;

        return matches ? Result.Success() : Result.Failure(ReturnErrors.SourceDistributionInvalid);
    }
}
