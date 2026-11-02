using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>BS-A3; FC A1: table <c>Attachments</c> (renamed from <c>BeneficiaryAttachments</c>), with the optional person
/// <c>BeneficiaryId</c>. No English column (BS-A1b's rule for new tables). <c>UploadedByEmployeeId</c> is a bare Guid, no FK to
/// Hr (cross-schema FKs are never declared).</summary>
internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("Attachments");
        builder.ConfigureEntityConventions();

        builder.Property(a => a.Title).HasMaxLength(Attachment.MaxTitleLength).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(a => a.OriginalName).HasMaxLength(Attachment.MaxOriginalNameLength).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(a => a.StoragePath).HasMaxLength(500).IsRequired();
        builder.Property(a => a.Sha256).HasMaxLength(64).IsRequired();

        builder.HasOne<Family>().WithMany().HasForeignKey(a => a.FamilyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.FamilyId, "IX_Attachments_FamilyId");
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(a => a.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.BeneficiaryId, "IX_Attachments_BeneficiaryId");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
