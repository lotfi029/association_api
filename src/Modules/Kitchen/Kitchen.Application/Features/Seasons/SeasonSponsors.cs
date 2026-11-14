using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Seasons;

/// <summary>Kitchen.Seasons.View. SE-A3 (N2/E5c): the season's declared supporters (active and inactive), names
/// resolved server-side.</summary>
internal sealed class GetSeasonSponsorsHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetSeasonSponsorsQuery, IReadOnlyList<SeasonSponsorItem>>
{
    public async Task<Result<IReadOnlyList<SeasonSponsorItem>>> HandleAsync(GetSeasonSponsorsQuery query, CancellationToken ct = default)
    {
        if (!await db.Seasons.ApplyKitchenScope(kitchenContext).AnyAsync(s => s.Id == query.SeasonId, ct))
        {
            return Result.Failure<IReadOnlyList<SeasonSponsorItem>>(SeasonErrors.NotFound);
        }

        List<SeasonSponsor> rows = await db.SeasonSponsors.AsNoTracking().Where(s => s.SeasonId == query.SeasonId)
            .OrderBy(s => s.Role).ThenBy(s => s.CreatedAtUtc).ToListAsync(ct);
        Dictionary<Guid, string> names = await Sponsors.NamesAsync(suppliers, rows.Select(r => (Guid?)r.SupplierId), ct);
        return Result.Success<IReadOnlyList<SeasonSponsorItem>>([.. rows.Select(r => new SeasonSponsorItem(
            r.Id, r.SeasonId, r.SupplierId, names.GetValueOrDefault(r.SupplierId), r.Role.ToString(), r.ContributionAr,
            currentUser.HasPermission(KitchenPermissions.Costing.View) ? r.PledgedAmount : null, r.Notes, r.IsActive))]); // FIX-2 (D2)
    }
}

internal sealed class AddSeasonSponsorValidator : AbstractValidator<AddSeasonSponsorCommand>
{
    public AddSeasonSponsorValidator()
    {
        RuleFor(c => c.SeasonId).NotEmpty();
        RuleFor(c => c.SupplierId).NotEmpty();
        RuleFor(c => c.Role).Must(r => EnumInput.TryParseDefined<SeasonSponsorRole>(r, out _)).WithMessage("دور الداعم غير صحيح.");
        RuleFor(c => c.ContributionAr).MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.PledgedAmount).GreaterThanOrEqualTo(0).When(c => c.PledgedAmount is not null).WithMessage("قيمة التعهد لا تكون سالبة.");
        // RV4 (KIT-L3): numeric(18,2) - scale and range, like the batch money (FIX-6 n4).
        RuleFor(c => c.PledgedAmount!.Value).PrecisionScale(18, 2, true).LessThanOrEqualTo(10_000_000m)
            .When(c => c.PledgedAmount is not null).WithMessage("قيمة التعهد بخانتين عشريتين على الأكثر ولا تتجاوز عشرة ملايين.");
    }
}

/// <summary>Kitchen.Seasons.Manage + the kitchen writable guard. SE-A3: a supporter must be an active supplier or
/// donor (<c>Meal.SponsorNotFound</c>); one row per (season, supplier, role) → 409 <c>Season.SponsorExists</c>
/// (checked, and the unique index backs a race). Allowed while the season is not Closed.</summary>
internal sealed class AddSeasonSponsorHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : ICommandHandler<AddSeasonSponsorCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddSeasonSponsorCommand command, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == command.SeasonId, ct);
        if (season is null)
        {
            return Result.Failure<Guid>(SeasonErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (season.Status == SeasonStatus.Closed)
        {
            return Result.Failure<Guid>(SeasonErrors.Closed);
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SupplierId, ct))
        {
            return Result.Failure<Guid>(MealErrors.SponsorNotFound);
        }

        EnumInput.TryParseDefined(command.Role, out SeasonSponsorRole role);
        if (await db.SeasonSponsors.AnyAsync(s => s.SeasonId == season.Id && s.SupplierId == command.SupplierId && s.Role == role, ct))
        {
            return Result.Failure<Guid>(SeasonErrors.SponsorExists);
        }

        Result<SeasonSponsor> sponsorResult = SeasonSponsor.Create(season.Id, command.SupplierId, role, command.ContributionAr?.Trim(), command.PledgedAmount, command.Notes?.Trim()).AddTo(db.SeasonSponsors);
        if (sponsorResult.IsFailure)
        {
            return sponsorResult.Error;
        }

        SeasonSponsor sponsor = sponsorResult.Value!;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            return Result.Failure<Guid>(SeasonErrors.SponsorExists);
        }

        return Result.Success(sponsor.Id);
    }
}

internal sealed class UpdateSeasonSponsorValidator : AbstractValidator<UpdateSeasonSponsorCommand>
{
    public UpdateSeasonSponsorValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.ContributionAr).MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.PledgedAmount).GreaterThanOrEqualTo(0).When(c => c.PledgedAmount is not null).WithMessage("قيمة التعهد لا تكون سالبة.");
        // RV4 (KIT-L3): numeric(18,2) - scale and range, like the batch money (FIX-6 n4).
        RuleFor(c => c.PledgedAmount!.Value).PrecisionScale(18, 2, true).LessThanOrEqualTo(10_000_000m)
            .When(c => c.PledgedAmount is not null).WithMessage("قيمة التعهد بخانتين عشريتين على الأكثر ولا تتجاوز عشرة ملايين.");
    }
}

/// <summary>Kitchen.Seasons.Manage + the kitchen writable guard; the season must not be Closed.</summary>
internal sealed class UpdateSeasonSponsorHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<UpdateSeasonSponsorCommand>
{
    public async Task<Result> HandleAsync(UpdateSeasonSponsorCommand command, CancellationToken ct = default)
    {
        Result<(SeasonSponsor Sponsor, Season Season)> found = await SponsorLookup.FindWritableAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return Result.Failure(found.Error);
        }

        found.Value.Sponsor.Update(command.ContributionAr?.Trim(), command.PledgedAmount, command.Notes?.Trim());

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Kitchen.Seasons.Manage. No hard delete (BR-007): a supporter is deactivated or reactivated.</summary>
internal sealed class SetSeasonSponsorActiveHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<SetSeasonSponsorActiveCommand>
{
    public async Task<Result> HandleAsync(SetSeasonSponsorActiveCommand command, CancellationToken ct = default)
    {
        Result<(SeasonSponsor Sponsor, Season Season)> found = await SponsorLookup.FindWritableAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return Result.Failure(found.Error);
        }

        found.Value.Sponsor.ChangeActive(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class SponsorLookup
{
    public static async Task<Result<(SeasonSponsor Sponsor, Season Season)>> FindWritableAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid sponsorId, CancellationToken ct)
    {
        SeasonSponsor? sponsor = await db.SeasonSponsors.FirstOrDefaultAsync(s => s.Id == sponsorId, ct);
        Season? season = sponsor is null ? null : await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == sponsor.SeasonId, ct);
        if (sponsor is null || season is null)
        {
            return Result.Failure<(SeasonSponsor, Season)>(SeasonErrors.SponsorNotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return Result.Failure<(SeasonSponsor, Season)>(scope.Error);
        }

        return season.Status == SeasonStatus.Closed
            ? Result.Failure<(SeasonSponsor, Season)>(SeasonErrors.Closed)
            : Result.Success((sponsor, season));
    }
}
