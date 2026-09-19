using BuildingBlocks;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class UserPermissionOverrideConfiguration : IEntityTypeConfiguration<UserPermissionOverride>
{
    public void Configure(EntityTypeBuilder<UserPermissionOverride> builder)
    {
        builder.ToTable("user_permission_overrides");
        builder.ConfigureEntityConventions();

        builder.Property(o => o.Permission).HasMaxLength(200).IsRequired();
        builder.Property(o => o.Reason).HasMaxLength(500);

        // One row per (user, permission) - a permission cannot be simultaneously granted and
        // denied for the same user; ACCESS-MANAGEMENT §2's UX_UPO_UserPermission.
        builder.HasIndex(o => new { o.UserId, o.Permission }).IsUnique();

        // No FK to a permission-catalog table (H1's decision to drop PermissionCatalogEntry) -
        // Permission is validated against IPermissionRegistry in the handler, not the database.
        builder.HasOne(o => o.User).WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(o => o.GrantedBy).WithMany().HasForeignKey(o => o.GrantedById).OnDelete(DeleteBehavior.Restrict);
    }
}
