using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

/// <summary>No <c>.ToTable(...)</c> - <c>IdentityDbContext</c>'s own <c>base.OnModelCreating</c>
/// already maps this to <c>AspNetUsers</c> (stock table name preserved, per the non-negotiable),
/// just under schema <c>hr</c> now (set once, for every table, by <c>HrDbContext.HasDefaultSchema</c>).
/// This configuration only adds the HR-specific columns Identity's own base mapping does not
/// know about.</summary>
internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.Property(e => e.EmployeeNumber).HasMaxLength(50).IsRequired();
        builder.HasIndex(e => e.EmployeeNumber).IsUnique();

        // Arabic collation (CLAUDE.md's answered questions #3) - deterministic ICU ar-EG, so
        // FR-EMP-009's name search and ORDER BY sort Arabic correctly while LIKE/pattern-op
        // indexes still work. Created by H2's migration (CREATE COLLATION ar_eg_icu ...).
        builder.Property(e => e.FirstNameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(e => e.LastNameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(e => e.FirstNameEn).HasMaxLength(150);
        builder.Property(e => e.LastNameEn).HasMaxLength(150);

        builder.Property(e => e.NationalId).HasMaxLength(14).IsRequired();
        builder.HasIndex(e => e.NationalId).IsUnique();

        builder.Property(e => e.EmploymentStatus).HasConversion<byte>();

        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.Address).HasMaxLength(500);

        // Bare FKs, no navigation collections back - Department/JobTitle/ContractType do not
        // need to know how many employees point at them for anything this module builds.
        builder.HasOne(e => e.Department).WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.JobTitle).WithMany().HasForeignKey(e => e.JobTitleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.ContractType).WithMany().HasForeignKey(e => e.ContractTypeId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.DepartmentId);
        builder.HasIndex(e => e.EmploymentStatus);

        // RV6 (HR-M5): one employee per email. Partial (NULL emails are free) and named in HasIndex itself so it is a second
        // index beside Identity's own non-unique EmailIndex on the same column, not a replacement of it (the N1 lesson).
        // RequireUniqueEmail stays false - see EmployeeReferenceRules.
        builder.HasIndex(e => e.NormalizedEmail, "IX_AspNetUsers_NormalizedEmail_Unique")
            .IsUnique()
            .HasFilter("\"NormalizedEmail\" IS NOT NULL");
    }
}
