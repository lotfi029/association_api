using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>BS-A3. No English column (BS-A1b's rule for new tables). <c>UploadedByEmployeeId</c> is a bare Guid, no FK to
/// Hr (cross-schema FKs are never declared).</summary>
internal sealed class BeneficiaryAttachmentConfiguration : IEntityTypeConfiguration<BeneficiaryAttachment>
{
    public void Configure(EntityTypeBuilder<BeneficiaryAttachment> builder)
    {
        builder.ToTable("BeneficiaryAttachments");
        builder.ConfigureEntityConventions();

        builder.Property(a => a.Title).HasMaxLength(BeneficiaryAttachment.MaxTitleLength).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(a => a.OriginalName).HasMaxLength(BeneficiaryAttachment.MaxOriginalNameLength).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(a => a.StoragePath).HasMaxLength(500).IsRequired();
        builder.Property(a => a.Sha256).HasMaxLength(64).IsRequired();

        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(a => a.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.BeneficiaryId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
