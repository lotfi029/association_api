using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Suppliers.Domain.Types;

namespace Suppliers.Infrastructure.Configurations;

internal sealed class SupplierTypeConfiguration : IEntityTypeConfiguration<SupplierType>
{
    public void Configure(EntityTypeBuilder<SupplierType> builder)
    {
        builder.ToTable("SupplierTypes", t => t.HasCheckConstraint("CK_SupplierTypes_SortOrder", "\"SortOrder\" >= 1"));
        builder.ConfigureEntityConventions();

        builder.Property(t => t.Code).HasMaxLength(40).IsRequired();
        builder.Property(t => t.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(t => t.Code).IsUnique();

        // The unique order is the raw-SQL deferrable constraint UX_SortOrder_SupplierTypes (migration); this index is
        // what the model knows (the J pattern).
        builder.HasIndex(t => t.SortOrder).HasDatabaseName("IX_SupplierTypes_SortOrder");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SupplierTypeRuleConfiguration : IEntityTypeConfiguration<SupplierTypeRule>
{
    public void Configure(EntityTypeBuilder<SupplierTypeRule> builder)
    {
        builder.ToTable("SupplierTypeRules");
        builder.HasKey(r => new { r.Feature, r.SupplierTypeId });
        builder.Property(r => r.Feature).HasMaxLength(40);
        builder.HasOne<SupplierType>().WithMany().HasForeignKey(r => r.SupplierTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.SupplierTypeId);
    }
}
