using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateCaseTypeValidator : AbstractValidator<CreateCaseTypeCommand>
{
    public CreateCaseTypeValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Beneficiaries.Settings.Manage. FR-BEN-001's own fixed initial set (Food Aid, Medical, Housing,
/// Education, Emergency, Other) is seeded data, not a hardcoded enum - a further case type is one
/// row through this endpoint.</summary>
internal sealed class CreateCaseTypeHandler(BeneficiariesDbContext db) : ICommandHandler<CreateCaseTypeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCaseTypeCommand command, CancellationToken ct = default)
    {
        Result<CaseType> caseTypeResult = CaseType.Create(command.NameAr);
        if (caseTypeResult.IsFailure)
        {
            return caseTypeResult.Error;
        }

        CaseType caseType = caseTypeResult.Value!;
        db.CaseTypes.Add(caseType);
        await db.SaveChangesAsync(ct);
        return Result.Success(caseType.Id);
    }
}

internal sealed class UpdateCaseTypeValidator : AbstractValidator<UpdateCaseTypeCommand>
{
    public UpdateCaseTypeValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateCaseTypeHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateCaseTypeCommand>
{
    public async Task<Result> HandleAsync(UpdateCaseTypeCommand command, CancellationToken ct = default)
    {
        CaseType? caseType = await db.CaseTypes.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (caseType is null)
        {
            return Result.Failure(LookupErrors.CaseTypeNotFound);
        }

        Result updated = caseType.Update(command.NameAr);
        if (updated.IsFailure)
        {
            return updated.Error;
        }


        if (command.IsActive)
        {
            caseType.Activate();
        }
        else
        {
            caseType.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetCaseTypesHandler(BeneficiariesDbContext db) : IQueryHandler<GetCaseTypesQuery, IReadOnlyList<CaseTypeSummary>>
{
    public async Task<Result<IReadOnlyList<CaseTypeSummary>>> HandleAsync(GetCaseTypesQuery query, CancellationToken ct = default)
    {
        IQueryable<CaseType> caseTypes = db.CaseTypes;
        if (!query.IncludeInactive)
        {
            caseTypes = caseTypes.Where(c => c.IsActive);
        }

        List<CaseTypeSummary> summaries = await caseTypes
            .OrderBy(c => c.NameAr).ThenBy(c => c.Id)
            .Select(c => new CaseTypeSummary(c.Id, c.NameAr, c.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<CaseTypeSummary>>(summaries);
    }
}
