using Kitchen.Domain.Kitchens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>Mirrors <c>WarehouseKeeperConfiguration</c>'s own shape - no
/// <c>ConfigureEntityConventions</c>, since <see cref="KitchenStaff"/> deliberately isn't a
/// <c>SharedKernel.Entity</c>.</summary>
internal sealed class KitchenStaffConfiguration : IEntityTypeConfiguration<KitchenStaff>
{
    public void Configure(EntityTypeBuilder<KitchenStaff> builder)
    {
        builder.ToTable("KitchenStaff");
        builder.HasKey(s => new { s.KitchenId, s.EmployeeId });

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(s => s.KitchenId).OnDelete(DeleteBehavior.Restrict);

        // EmployeeId is a bare Guid, no navigation and no foreign key to Hr - FR-INT-INV-001,
        // mirrored here.
        builder.HasIndex(s => s.EmployeeId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
