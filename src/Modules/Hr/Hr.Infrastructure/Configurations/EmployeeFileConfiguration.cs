using BuildingBlocks;
using Hr.Domain.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class EmployeeFileConfiguration : IEntityTypeConfiguration<EmployeeFile>
{
    public void Configure(EntityTypeBuilder<EmployeeFile> builder)
    {
        builder.ToTable("employee_files");
        builder.ConfigureEntityConventions();

        builder.Property(f => f.Purpose).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(f => f.OriginalName).HasMaxLength(255).IsRequired();
        builder.Property(f => f.RelativePath).HasMaxLength(500).IsRequired();
        builder.Property(f => f.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(f => f.Sha256).HasMaxLength(64).IsRequired();

        // No navigation to Employee - matches this module's established bare-Guid pattern
        // (Department.ManagerId, Employee.ProfileImageFileId) for a same-schema reference nothing
        // needs to eagerly load.
        builder.Property(f => f.EmployeeId);
        builder.HasIndex(f => new { f.EmployeeId, f.Purpose });
    }
}
