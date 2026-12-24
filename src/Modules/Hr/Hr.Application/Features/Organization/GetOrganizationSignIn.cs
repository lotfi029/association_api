using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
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
