using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

/// <summary>No <c>.ToTable(...)</c> - stays on the stock <c>AspNetRoles</c> mapping. The unique index on the trimmed Arabic name,
/// <c>UX_AspNetRoles_NameAr</c>, is only in its migration: EF can't model an index on an expression.</summary>
internal sealed class AppRoleConfiguration : IEntityTypeConfiguration<AppRole>
{
    public void Configure(EntityTypeBuilder<AppRole> builder)
    {
        builder.Property(r => r.NameAr).HasMaxLength(100);
        builder.Property(r => r.Description).HasMaxLength(500);
    }
}
