using BuildingBlocks;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.ConfigureEntityConventions();

        builder.Property(t => t.TokenHash).HasMaxLength(256).IsRequired();
        // The lookup a refresh call makes - find the row by the hash of the presented token.
        builder.HasIndex(t => t.TokenHash).IsUnique();

        // A3: matches AspNetUsers.SecurityStamp's own column length (Identity's default).
        builder.Property(t => t.SecurityStampSnapshot).HasMaxLength(256).IsRequired();

        builder.HasIndex(t => t.EmployeeId);

        builder.HasOne<Employee>().WithMany().HasForeignKey(t => t.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}
