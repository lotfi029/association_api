using BuildingBlocks;
using Finance.Domain.Funds;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class FundConfiguration : IEntityTypeConfiguration<Fund>
{
    public void Configure(EntityTypeBuilder<Fund> builder)
    {
        builder.ToTable("Funds", t =>
        {
            t.HasCheckConstraint("CK_Funds_Kind", "\"Kind\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Funds_ServesModule", "\"ServesModule\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Funds_Parent", "\"ParentFundId\" <> \"Id\"");
        });
        builder.ConfigureEntityConventions();

        builder.Property(f => f.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(f => f.Code).IsUnique();
        builder.Property(f => f.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(f => f.Notes).HasMaxLength(500);
        builder.Property(f => f.Kind).HasConversion<byte>();

        // D-FIN-7: one General, one Kitchen and (rev. 2, D-R2-8) one Loan fund, ever (all system, never deactivated);
        // any number of Other.
        builder.HasIndex(f => f.Kind, "UX_Funds_SystemKind").IsUnique().HasFilter("\"Kind\" IN (1, 2, 4)");

        builder.Property(f => f.AllowNegative).HasDefaultValue(false);
        builder.Property(f => f.ServesModule).HasConversion<byte?>();
        builder.HasIndex(f => f.ServesModule, "UX_Funds_ServesModule").IsUnique().HasFilter("\"ServesModule\" IS NOT NULL AND \"IsActive\"");
        builder.HasOne<Fund>().WithMany().HasForeignKey(f => f.ParentFundId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>The same composite-key shape as <c>KitchenStaffConfiguration</c> - no <c>ConfigureEntityConventions</c>, since
/// <see cref="FundAccess"/> is not an <c>Entity</c>. <c>EmployeeId</c>/<c>GrantedBy</c> are bare Guids into Hr.</summary>
internal sealed class FundAccessConfiguration : IEntityTypeConfiguration<FundAccess>
{
    public void Configure(EntityTypeBuilder<FundAccess> builder)
    {
        builder.ToTable("FundAccess");
        builder.HasKey(a => new { a.FundId, a.EmployeeId });
        builder.HasOne<Fund>().WithMany().HasForeignKey(a => a.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.EmployeeId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
