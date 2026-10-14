using BuildingBlocks;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Production;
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

        // KFIX-1/F4: a second, named, partial unique index on the SAME column - giving it its own
        // explicit name is what keeps EF from collapsing the two into one (N1's own
        // Beneficiaries.NationalId lesson for this exact shape). "Live" means Draft(1)/
        // Submitted(2)/PartiallyIssued(3) - at most one such request may ever point at the same
        // plan; GenerateShortageRequestHandler checks this in application code first and catches
        // the 23505 as a race backstop for the concurrent-click case.
        //
        // SE-A2 (F1): widened to one live request per (plan, purpose, source PO) - a plan may now have an
        // Initial request and a TopUp per purchase order (and a ReRequest) live together. Same name, so every
        // 23505 catch site keeps matching it; NULLS NOT DISTINCT so a null source PO still collides.
        builder.HasIndex(r => new { r.SourcePlanId, r.Purpose, r.SourcePurchaseOrderId }, "IX_MaterialRequests_SourcePlanId_Live")
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3) AND \"Purpose\" <> 5");
        // KX (FR-017, review finding 3): ... and Purpose 5 (Extra) is outside it - every extra has its own request, so
        // a plan can carry several live Extra requests. Their own uniqueness is the index below (C3).

        // KX (C3, X-D18): one live request per (extra, source PO) - the approval-time request (no PO) and one per
        // received purchase order. The PO-received inbox handler checks for an existing row first and relies on this.
        builder.HasIndex(r => new { r.SourceExtraId, r.SourcePurchaseOrderId }, "UX_MaterialRequests_SourceExtra_Live")
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"SourceExtraId\" IS NOT NULL AND \"Status\" IN (1,2,3)");
        builder.HasOne<ProductionExtra>().WithMany().HasForeignKey(r => r.SourceExtraId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(r => r.Purpose).HasConversion<byte>().HasDefaultValue(MaterialRequestPurpose.Manual).HasSentinel(MaterialRequestPurpose.Manual);
        builder.HasIndex(r => r.SourcePurchaseOrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
