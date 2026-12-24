using Hr.Domain.Identity;
using Hr.Domain.Preferences;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

/// <summary>OP-71: one row per employee, one <c>text[]</c> column per list - a save updates only the column it changed.</summary>
internal sealed class EmployeePreferencesConfiguration : IEntityTypeConfiguration<EmployeePreferences>
{
    public void Configure(EntityTypeBuilder<EmployeePreferences> builder)
    {
        builder.ToTable("employee_preferences");
        builder.HasKey(p => p.EmployeeId);
        builder.Property(p => p.EmployeeId).ValueGeneratedNever();

        builder.Property(p => p.MenuPins).IsRequired();
        builder.Property(p => p.CreatePins).IsRequired();
        builder.Property(p => p.ReportPins).IsRequired();

        builder.HasOne<Employee>().WithOne().HasForeignKey<EmployeePreferences>(p => p.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}
