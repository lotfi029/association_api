using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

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

internal sealed class UpdateBeneficiaryHandler(BeneficiariesDbContext db, TimeProvider timeProvider) : ICommandHandler<UpdateBeneficiaryCommand>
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

        // RV3 (INV-F14): a blank national id is "none" (null) - stored as "" it collided with the next
        // blank one on UX_Beneficiaries_NationalId (filter: NationalId IS NOT NULL) as a generic 409.
        string? nationalId = string.IsNullOrWhiteSpace(command.NationalId) ? null : command.NationalId;
        if (nationalId is not null)
        {
            bool taken = await db.Beneficiaries
                .AnyAsync(b => b.NationalId == nationalId && b.IsActive && b.Id != command.Id, ct);
            if (taken)
            {
                return Result.Failure(BeneficiaryErrors.NationalIdTaken);
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        beneficiary.Update(
            command.FullNameAr, command.FullNameEn, nationalId, command.DateOfBirth, command.Phone,
            command.SocialStatusId, command.CaseTypeId, command.HouseholdSize, command.Address, command.Notes, today);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
