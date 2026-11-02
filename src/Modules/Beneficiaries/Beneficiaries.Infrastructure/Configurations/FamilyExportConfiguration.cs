using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>FC A4: <c>ben."FamilyExports"</c> - no foreign key to the family (an export is history; the family delete must
/// not be blocked by it).</summary>
internal sealed class FamilyExportConfiguration : IEntityTypeConfiguration<FamilyExport>
{
    public void Configure(EntityTypeBuilder<FamilyExport> builder)
    {
        builder.ToTable("FamilyExports");
        builder.ConfigureEntityConventions();
        builder.Property(e => e.ExportNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(e => e.ExportNumber, "UX_FamilyExports_Number").IsUnique();
        builder.Property(e => e.Template).HasMaxLength(20).IsRequired();
        builder.Property(e => e.Format).HasMaxLength(10).IsRequired();
        builder.Property(e => e.Sections).HasMaxLength(100).IsRequired();
        builder.HasIndex(e => e.FamilyId, "IX_FamilyExports_FamilyId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
