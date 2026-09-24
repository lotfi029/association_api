using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MaterialRequestConfiguration : IEntityTypeConfiguration<MaterialRequest>
{
    public void Configure(EntityTypeBuilder<MaterialRequest> builder)
    {
        builder.ToTable("MaterialRequests");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();

        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.RejectReason).HasMaxLength(500);

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(r => r.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.KitchenId);

        // SourcePlanId is intra-schema (ProductionPlans) but nullable - no cascade concerns since
        // a plan is never hard-deleted (BR-007).
        builder.HasIndex(r => r.SourcePlanId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
