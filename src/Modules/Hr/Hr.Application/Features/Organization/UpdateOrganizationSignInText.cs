using BuildingBlocks.Messaging;
using Hr.Contracts.Organization;
using Hr.Domain.Organization;
using Hr.Infrastructure;
using Hr.Infrastructure.Organization;
using Microsoft.Extensions.Configuration;
using SharedKernel;

namespace Hr.Application.Features.Organization;

/// <summary>OP-80: saves the two lines only (Settings.Update). The rules, and their refusals in both languages, are
/// <see cref="OrganizationProfile.SetSignInText"/>.</summary>
internal sealed class UpdateOrganizationSignInTextHandler(HrDbContext db, IConfiguration configuration, OrganizationBrandingCache cache)
    : ICommandHandler<UpdateOrganizationSignInTextCommand>
{
    public async Task<Result> HandleAsync(UpdateOrganizationSignInTextCommand command, CancellationToken ct = default)
    {
        Result<OrganizationProfile> profile = await OrganizationProfileLoad.ForWriteAsync(db, configuration, ct);
        if (profile.IsFailure)
        {
            return profile.Error;
        }

        Result saved = profile.Value!.SetSignInText(command.Line1, command.Line2);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return Result.Success();
    }
}
