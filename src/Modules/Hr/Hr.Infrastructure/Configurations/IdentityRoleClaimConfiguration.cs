using BuildingBlocks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

/// <summary>
/// No <c>.ToTable(...)</c> - stays on the stock <c>AspNetRoleClaims</c> mapping. Missing until H4
/// (H2's 13 configurations didn't include one - nothing wrote a role claim yet); H4 is the first
/// real writer, so this is where the gap against Association's actual schema
/// (<c>schema.generated.sql</c>'s <c>CK_RoleClaims_Type</c> + <c>UX_RoleClaims</c>) gets closed.
/// <c>ClaimType</c> is pinned to <see cref="PermissionClaim.Type"/> ("permissions") rather than
/// Association's "permission" (singular) - matching this repo's own already-established constant
/// (H3's <c>EffectivePermissionService</c> already reads role claims filtered on it), not
/// introducing a second, different string for the same concept.
/// </summary>
internal sealed class IdentityRoleClaimConfiguration : IEntityTypeConfiguration<IdentityRoleClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRoleClaim<Guid>> builder)
    {
        builder.ToTable("AspNetRoleClaims", t =>
            t.HasCheckConstraint("CK_RoleClaims_Type", $"\"ClaimType\" = '{PermissionClaim.Type}'"));

        builder.Property(rc => rc.ClaimType).HasMaxLength(200).IsRequired();
        builder.Property(rc => rc.ClaimValue).HasMaxLength(200).IsRequired();

        builder.HasIndex(rc => new { rc.RoleId, rc.ClaimType, rc.ClaimValue }).IsUnique().HasDatabaseName("UX_RoleClaims");
    }
}
