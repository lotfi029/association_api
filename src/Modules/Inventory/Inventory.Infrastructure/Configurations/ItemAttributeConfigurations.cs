using BuildingBlocks;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV3 (ERD §3): ItemAttributes - the name is unique.</summary>
internal sealed class ItemAttributeConfiguration : IEntityTypeConfiguration<ItemAttribute>
{
    public void Configure(EntityTypeBuilder<ItemAttribute> builder)
    {
        builder.ToTable("ItemAttributes");
        builder.ConfigureEntityConventions();
        builder.Property(a => a.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => a.Code).IsUnique();
        builder.Property(a => a.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(a => a.NameAr).IsUnique();
        // J (D-7): the deferrable unique constraint is raw SQL (JUniqueOrder); the model keeps this plain index.
        builder.HasIndex(a => a.SortOrder).HasDatabaseName("IX_ItemAttributes_SortOrder");
        // INV3-UA (U1).
        builder.Property(a => a.IsUnit).HasDefaultValue(false);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>INV3 (ERD §3): ItemAttributeValues - unique (attribute, value) and (attribute, code).</summary>
internal sealed class ItemAttributeValueConfiguration : IEntityTypeConfiguration<ItemAttributeValue>
{
    public void Configure(EntityTypeBuilder<ItemAttributeValue> builder)
    {
        builder.ToTable("ItemAttributeValues");
        builder.ConfigureEntityConventions();
        builder.Property(v => v.Value).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(v => v.Code).HasMaxLength(20).IsRequired();
        builder.HasOne<ItemAttribute>().WithMany().HasForeignKey(v => v.AttributeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.AttributeId, v.Value }).IsUnique();
        builder.HasIndex(v => new { v.AttributeId, v.Code }).IsUnique();
        builder.HasIndex(v => new { v.AttributeId, v.SortOrder }).HasDatabaseName("IX_ItemAttributeValues_AttributeId_SortOrder");
        // INV3-UA (U2): a unit attribute's value names one unit, once per attribute.
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(v => v.UomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.AttributeId, v.UomId })
            .IsUnique()
            .HasFilter("\"UomId\" IS NOT NULL")
            .HasDatabaseName("UX_ItemAttributeValues_AttributeId_UomId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>INV3 (ERD §3): ItemTemplateAttributes (template, attribute).</summary>
internal sealed class ItemTemplateAttributeConfiguration : IEntityTypeConfiguration<ItemTemplateAttribute>
{
    public void Configure(EntityTypeBuilder<ItemTemplateAttribute> builder)
    {
        builder.ToTable("ItemTemplateAttributes");
        builder.HasKey(a => new { a.TemplateId, a.AttributeId });
        builder.HasOne<Item>().WithMany().HasForeignKey(a => a.TemplateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ItemAttribute>().WithMany().HasForeignKey(a => a.AttributeId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>INV3 (ERD §3): ItemVariantAttributes (variant, attribute) → value.</summary>
internal sealed class ItemVariantAttributeConfiguration : IEntityTypeConfiguration<ItemVariantAttribute>
{
    public void Configure(EntityTypeBuilder<ItemVariantAttribute> builder)
    {
        builder.ToTable("ItemVariantAttributes");
        builder.HasKey(a => new { a.ItemId, a.AttributeId });
        builder.HasOne<Item>().WithMany().HasForeignKey(a => a.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ItemAttribute>().WithMany().HasForeignKey(a => a.AttributeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ItemAttributeValue>().WithMany().HasForeignKey(a => a.ValueId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.ValueId);
    }
}

/// <summary>INV3 (ERD §3): UomConversions - one row per unit pair in either direction (expression index in the migration).</summary>
internal sealed class UomConversionConfiguration : IEntityTypeConfiguration<UomConversion>
{
    public void Configure(EntityTypeBuilder<UomConversion> builder)
    {
        builder.ToTable("UomConversions", t =>
        {
            t.HasCheckConstraint("CK_UomConversions_Factor", "\"Factor\" > 0");
            t.HasCheckConstraint("CK_UomConversions_Units", "\"FromUomId\" <> \"ToUomId\"");
        });
        builder.ConfigureEntityConventions();
        builder.Property(c => c.Factor).HasPrecision(28, 10);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(c => c.FromUomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(c => c.ToUomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.ToUomId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>INV3 (ERD §3): ItemUoms (item, unit) → factor to the stock unit.</summary>
internal sealed class ItemUomConfiguration : IEntityTypeConfiguration<ItemUom>
{
    public void Configure(EntityTypeBuilder<ItemUom> builder)
    {
        builder.ToTable("ItemUoms", t => t.HasCheckConstraint("CK_ItemUoms_Factor", "\"Factor\" > 0"));
        builder.HasKey(u => new { u.ItemId, u.UomId });
        builder.Property(u => u.Factor).HasPrecision(28, 10);
        builder.HasOne<Item>().WithMany().HasForeignKey(u => u.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(u => u.UomId).OnDelete(DeleteBehavior.Restrict);
    }
}
