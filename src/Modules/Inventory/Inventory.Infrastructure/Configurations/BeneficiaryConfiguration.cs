using BuildingBlocks;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>
/// design doc §3: two indexes on <c>NationalId</c>, not one - a filtered unique constraint
/// (national id is optional but must not collide while the beneficiary is active) plus a plain
/// non-unique search index (the list grid's search column, which must still find an inactive
/// beneficiary). WBF's own migration history collapsed these into one index by accident on its
/// first attempt (two unnamed <c>HasIndex</c> calls on the same property silently merge) and
/// needed a follow-up migration to split them - avoided here by naming both indexes explicitly
/// from the start.
/// </summary>
internal sealed class BeneficiaryConfiguration : IEntityTypeConfiguration<Beneficiary>
{
    public void Configure(EntityTypeBuilder<Beneficiary> builder)
    {
        builder.ToTable("Beneficiaries");
        builder.ConfigureEntityConventions();

        builder.Property(b => b.BeneficiaryNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(b => b.BeneficiaryNumber).IsUnique().HasDatabaseName("UX_Beneficiaries_Number");

        builder.Property(b => b.FullNameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(b => b.FullNameEn).HasMaxLength(150);
        builder.Property(b => b.NationalId).HasMaxLength(30);
        builder.Property(b => b.Phone).HasMaxLength(30);
        builder.Property(b => b.Address).HasMaxLength(300);
        builder.Property(b => b.Notes).HasMaxLength(500);

        // Named directly in the HasIndex call itself, not only via a trailing HasDatabaseName -
        // two HasIndex calls on the identical property list with no distinguishing name in the
        // call merge into ONE index in EF Core (WBF's own migration history hit exactly this and
        // needed a follow-up migration to split them; naming both from the HasIndex call avoids
        // rediscovering it here).
        builder.HasIndex(b => b.NationalId, "UX_Beneficiaries_NationalId")
            .IsUnique()
            .HasFilter("\"NationalId\" IS NOT NULL AND \"IsActive\"");
        builder.HasIndex(b => b.NationalId, "IX_Beneficiaries_NationalId_Search");

        builder.HasOne<SocialStatus>().WithMany().HasForeignKey(b => b.SocialStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CaseType>().WithMany().HasForeignKey(b => b.CaseTypeId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
