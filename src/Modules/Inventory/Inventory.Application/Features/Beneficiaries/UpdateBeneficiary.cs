using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class UpdateBeneficiaryValidator : AbstractValidator<UpdateBeneficiaryCommand>
{
    public UpdateBeneficiaryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.FullNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.FullNameEn).MaximumLength(150);
        RuleFor(c => c.NationalId).MaximumLength(30);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        RuleFor(c => c.CaseTypeId).NotEmpty();
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateBeneficiaryHandler(InventoryDbContext db, TimeProvider timeProvider) : ICommandHandler<UpdateBeneficiaryCommand>
{
    public async Task<Result> HandleAsync(UpdateBeneficiaryCommand command, CancellationToken ct = default)
    {
        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (!await db.SocialStatuses.AnyAsync(s => s.Id == command.SocialStatusId, ct))
        {
            return Result.Failure(BeneficiaryErrors.SocialStatusNotFound);
        }

        if (!await db.CaseTypes.AnyAsync(c => c.Id == command.CaseTypeId, ct))
        {
            return Result.Failure(BeneficiaryErrors.CaseTypeNotFound);
        }

        if (!string.IsNullOrWhiteSpace(command.NationalId))
        {
            bool taken = await db.Beneficiaries
                .AnyAsync(b => b.NationalId == command.NationalId && b.IsActive && b.Id != command.Id, ct);
            if (taken)
            {
                return Result.Failure(BeneficiaryErrors.NationalIdTaken);
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        beneficiary.Update(
            command.FullNameAr, command.FullNameEn, command.NationalId, command.DateOfBirth, command.Phone,
            command.SocialStatusId, command.CaseTypeId, command.HouseholdSize, command.Address, command.Notes, today);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
