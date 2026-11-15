using BuildingBlocks;
using Inventory.Domain.Items;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV3 (ERD §3): ItemGroups - a self-referencing tree, bare FK, no navigation.</summary>
internal sealed class ItemGroupConfiguration : IEntityTypeConfiguration<ItemGroup>
{
    public void Configure(EntityTypeBuilder<ItemGroup> builder)
    {
        builder.ToTable("ItemGroups");
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.HasOne<ItemGroup>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);

        // J (D-7): the UNIQUE ... DEFERRABLE INITIALLY DEFERRED constraint is raw SQL (JUniqueOrder) - EF can't express a
        // deferrable unique constraint, so the model holds only this plain index on the same columns.
        builder.HasIndex(c => new { c.ParentId, c.SortOrder }).HasDatabaseName("IX_ItemGroups_ParentId_SortOrder");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
