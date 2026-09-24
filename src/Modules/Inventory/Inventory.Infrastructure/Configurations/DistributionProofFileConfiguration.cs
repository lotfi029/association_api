using BuildingBlocks;
using Inventory.Domain.Distribution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class DistributionProofFileConfiguration : IEntityTypeConfiguration<DistributionProofFile>
{
    public void Configure(EntityTypeBuilder<DistributionProofFile> builder)
    {
        builder.ToTable("DistributionProofFiles");
        builder.ConfigureEntityConventions();

        builder.Property(f => f.OriginalName).HasMaxLength(260).IsRequired();
        builder.Property(f => f.RelativePath).HasMaxLength(500).IsRequired();
        builder.Property(f => f.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(f => f.Sha256).HasMaxLength(64).IsRequired();

        builder.HasOne<Distribution>().WithMany().HasForeignKey(f => f.DistributionId).OnDelete(DeleteBehavior.Restrict);

        // UploadedByEmployeeId is a bare Guid, no FK to Hr - FR-INT-INV-001.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
