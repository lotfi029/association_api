using BuildingBlocks.Documents;
using BuildingBlocks.Persistence;
using Hr.Domain.Organization;
using Hr.Infrastructure;
using Hr.Infrastructure.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;

namespace Hr.Application.Features.Organization;

/// <summary>LH / OP-80: the one profile row, loaded for a write that changes only part of it (the logo, the sign-in text).
/// When that write is the first save, the row is staged with the current (default) letterhead values; the caller saves.</summary>
internal static class OrganizationProfileLoad
{
    public static async Task<Result<OrganizationProfile>> ForWriteAsync(HrDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        OrganizationProfile? profile = await db.OrganizationProfiles.FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile is not null)
        {
            return profile;
        }

        var d = OrganizationBranding.From(configuration);
        return OrganizationProfile.Create(new OrganizationValues(
            d.NameAr, d.NameLatin, d.MinistryAr, d.MinistryLatin, d.RegistrationNo, d.RegistrationYear, d.Address, d.Phone))
            .AddTo(db.OrganizationProfiles);
    }
}
