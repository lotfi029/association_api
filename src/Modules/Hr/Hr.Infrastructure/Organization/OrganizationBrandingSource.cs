using BuildingBlocks.Documents;
using Hr.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Hr.Infrastructure.Organization;

/// <summary>LH: the last-read letterhead, shared by every request. A save calls <see cref="Invalidate"/>, so the next export
/// reads the new values; the cache also expires after <see cref="Lifetime"/> in case another instance saved.</summary>
internal sealed class OrganizationBrandingCache(TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private OrganizationBranding? _value;
    private DateTimeOffset _readAt;

    public OrganizationBranding? Get()
    {
        lock (_gate)
        {
            return _value is not null && timeProvider.GetUtcNow() - _readAt < Lifetime ? _value : null;
        }
    }

    public void Set(OrganizationBranding value)
    {
        lock (_gate)
        {
            _value = value;
            _readAt = timeProvider.GetUtcNow();
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _value = null;
        }
    }
}

/// <summary>LH: <see cref="IOrganizationBrandingSource"/> - the saved letterhead row (and its logo), else the defaults from
/// <see cref="OrganizationBranding.From"/>. Read per request through the cache.</summary>
internal sealed class OrganizationBrandingSource(HrDbContext db, IConfiguration configuration, OrganizationBrandingCache cache)
    : IOrganizationBrandingSource
{
    public async Task<OrganizationBranding> GetAsync(CancellationToken ct = default)
    {
        if (cache.Get() is { } cached)
        {
            return cached;
        }

        OrganizationBranding branding = await ReadAsync(db, configuration, ct);
        cache.Set(branding);
        return branding;
    }

    public static async Task<OrganizationBranding> ReadAsync(HrDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        OrganizationProfile? profile = await db.OrganizationProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile is null)
        {
            return OrganizationBranding.From(configuration);
        }

        OrganizationLogo? logo = profile.LogoId is { } logoId
            ? await db.OrganizationLogos.AsNoTracking().FirstOrDefaultAsync(l => l.Id == logoId, ct)
            : null;

        return new OrganizationBranding(
            profile.NameAr, profile.NameLatin, profile.MinistryAr, profile.MinistryLatin,
            profile.RegistrationNo, profile.RegistrationYear, profile.Address, profile.Phone,
            logo?.Content, logo?.ContentType);
    }
}
