using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateSocialStatusValidator : AbstractValidator<CreateSocialStatusCommand>
{
    public CreateSocialStatusValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

/// <summary>Settings.Update. FR-BEN-001's own fixed initial set (Widowed, Divorced, Married,
/// Single, Orphan, Other) is seeded data, not a hardcoded enum - a further status is one row
/// through this endpoint.</summary>
internal sealed class CreateSocialStatusHandler(BeneficiariesDbContext db) : ICommandHandler<CreateSocialStatusCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSocialStatusCommand command, CancellationToken ct = default)
    {
        var status = SocialStatus.Create(command.NameAr, command.NameEn);
        db.SocialStatuses.Add(status);
        await db.SaveChangesAsync(ct);
        return Result.Success(status.Id);
    }
}

internal sealed class UpdateSocialStatusValidator : AbstractValidator<UpdateSocialStatusCommand>
{
    public UpdateSocialStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

internal sealed class UpdateSocialStatusHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateSocialStatusCommand>
{
    public async Task<Result> HandleAsync(UpdateSocialStatusCommand command, CancellationToken ct = default)
    {
        SocialStatus? status = await db.SocialStatuses.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (status is null)
        {
            return Result.Failure(LookupErrors.SocialStatusNotFound);
        }

        status.Update(command.NameAr, command.NameEn);

        if (command.IsActive)
        {
            status.Activate();
        }
        else
        {
            status.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetSocialStatusesHandler(BeneficiariesDbContext db) : IQueryHandler<GetSocialStatusesQuery, IReadOnlyList<SocialStatusSummary>>
{
    public async Task<Result<IReadOnlyList<SocialStatusSummary>>> HandleAsync(GetSocialStatusesQuery query, CancellationToken ct = default)
    {
        IQueryable<SocialStatus> statuses = db.SocialStatuses;
        if (!query.IncludeInactive)
        {
            statuses = statuses.Where(s => s.IsActive);
        }

        List<SocialStatusSummary> summaries = await statuses
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SocialStatusSummary(s.Id, s.NameAr, s.NameEn, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SocialStatusSummary>>(summaries);
    }
}
