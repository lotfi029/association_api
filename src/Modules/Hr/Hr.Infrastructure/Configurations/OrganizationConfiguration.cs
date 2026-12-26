using BuildingBlocks;
using Hr.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class OrganizationProfileConfiguration : IEntityTypeConfiguration<OrganizationProfile>
{
    public void Configure(EntityTypeBuilder<OrganizationProfile> builder)
    {
        builder.ToTable("organization_profile");
        builder.ConfigureEntityConventions();

        builder.Property(p => p.NameAr).HasMaxLength(150).IsRequired();
        builder.Property(p => p.NameLatin).HasMaxLength(150);
        builder.Property(p => p.MinistryAr).HasMaxLength(150);
        builder.Property(p => p.MinistryLatin).HasMaxLength(150);
        builder.Property(p => p.RegistrationNo).HasMaxLength(20);
        builder.Property(p => p.RegistrationYear).HasMaxLength(4);
        builder.Property(p => p.Address).HasMaxLength(250);
        builder.Property(p => p.Phone).HasMaxLength(50);
        builder.Property(p => p.LogoId);
        builder.Property(p => p.SignInLine1).HasMaxLength(OrganizationProfile.MaxSignInLineLength);
        builder.Property(p => p.SignInLine2).HasMaxLength(OrganizationProfile.MaxSignInLineLength);
        builder.HasOne<OrganizationLogo>().WithMany().HasForeignKey(p => p.LogoId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>OP-122: the table has no reader or writer left; it stays mapped so that no migration drops the saved pictures
/// (see <see cref="OrganizationLogo"/>).</summary>
internal sealed class OrganizationLogoConfiguration : IEntityTypeConfiguration<OrganizationLogo>
{
    public void Configure(EntityTypeBuilder<OrganizationLogo> builder)
    {
        builder.ToTable("organization_logos");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Content).IsRequired();
        builder.Property(l => l.ContentType).HasMaxLength(50).IsRequired();
        builder.Property(l => l.FileName).HasMaxLength(255).IsRequired();
        builder.Property(l => l.UploadedBy);
        builder.Property(l => l.UploadedAtUtc);
    }
}
