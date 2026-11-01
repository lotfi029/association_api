using Beneficiaries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>BS-A2: the beneficiary ↔ case type link (many-to-many). PK on both ids; both FKs Restrict, so neither a case type
/// nor a beneficiary can disappear under a link; an index on <c>CaseTypeId</c> for the "any match" filter.</summary>
internal sealed class FamilyCaseTypeConfiguration : IEntityTypeConfiguration<FamilyCaseType>
{
    public void Configure(EntityTypeBuilder<FamilyCaseType> builder)
    {
        builder.ToTable("FamilyCaseTypes");
        builder.HasKey(l => new { l.FamilyId, l.CaseTypeId });
        builder.HasOne<Family>().WithMany().HasForeignKey(l => l.FamilyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CaseType>().WithMany().HasForeignKey(l => l.CaseTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.CaseTypeId, "IX_FamilyCaseTypes_CaseTypeId");
    }
}
