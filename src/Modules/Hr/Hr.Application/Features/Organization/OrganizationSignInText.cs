using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Hr.Contracts.Organization;
using Hr.Domain.Organization;
using Hr.Infrastructure;
using Hr.Infrastructure.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;

namespace Hr.Application.Features.Organization;

/// <summary>OP-80: the public read of the sign-in panel. With nothing saved it gives the default name only: the other
/// defaults are the printed letterhead's, and the panel shows only what the association saved.</summary>
internal sealed class GetOrganizationSignInHandler(HrDbContext db, IConfiguration configuration)
    : IQueryHandler<GetOrganizationSignInQuery, OrganizationSignIn>
{
    public async Task<Result<OrganizationSignIn>> HandleAsync(GetOrganizationSignInQuery query, CancellationToken ct = default)
    {
        OrganizationProfile? p = await db.OrganizationProfiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == OrganizationProfile.SingletonId, ct);
        return p is null
            ? new OrganizationSignIn(OrganizationBranding.From(configuration).NameAr, null, null, null, null, null)
            : new OrganizationSignIn(p.NameAr, p.SignInLine1, p.SignInLine2, p.Address, p.Phone, p.RegistrationNo);
    }
}

/// <summary>OP-80: saves the two lines only (Settings.Update). The rules, and their refusals in both languages, are
/// <see cref="OrganizationProfile.SetSignInText"/>.</summary>
internal sealed class UpdateOrganizationSignInTextHandler(HrDbContext db, IConfiguration configuration, OrganizationBrandingCache cache)
    : ICommandHandler<UpdateOrganizationSignInTextCommand>
{
    public async Task<Result> HandleAsync(UpdateOrganizationSignInTextCommand command, CancellationToken ct = default)
    {
        OrganizationProfile? profile = await db.OrganizationProfiles.FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile is null)
        {
            // First save is the sign-in text: keep the current (default) letterhead with it, as the logo upload does.
            var d = OrganizationBranding.From(configuration);
            Result<OrganizationProfile> created = OrganizationProfile.Create(new OrganizationValues(
                d.NameAr, d.NameLatin, d.MinistryAr, d.MinistryLatin, d.RegistrationNo, d.RegistrationYear, d.Address, d.Phone))
                .AddTo(db.OrganizationProfiles);
            if (created.IsFailure)
            {
                return created.Error;
            }

            profile = created.Value!;
        }

        Result saved = profile.SetSignInText(command.Line1, command.Line2);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return Result.Success();
    }
}
