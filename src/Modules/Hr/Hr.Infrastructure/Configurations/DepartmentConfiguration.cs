using BuildingBlocks;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("departments");
        builder.ConfigureEntityConventions();

        builder.Property(d => d.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(d => d.Code).IsUnique();

        // Arabic collation (B2/H2's decision, CLAUDE.md's answered questions #3) - deterministic
        // ICU ar-EG, so FR-EMP-009's department-name search and ORDER BY sort Arabic correctly
        // while LIKE/pattern-op indexes still work.
        builder.Property(d => d.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(d => d.NameEn).HasMaxLength(150);

        // Bare Guid, no navigation to Employee (this file's own class-level reasoning in
        // Hr.Domain) - H8's scope narrowing and H10's assign/unassign read the id directly.
        builder.Property(d => d.ManagerId);
        builder.HasIndex(d => d.ManagerId);
    }
}
