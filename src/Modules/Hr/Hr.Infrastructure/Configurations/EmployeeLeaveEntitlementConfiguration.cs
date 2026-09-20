using BuildingBlocks;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class EmployeeLeaveEntitlementConfiguration : IEntityTypeConfiguration<EmployeeLeaveEntitlement>
{
    public void Configure(EntityTypeBuilder<EmployeeLeaveEntitlement> builder)
    {
        builder.ToTable("employee_leave_entitlements");
        builder.ConfigureEntityConventions();

        builder.Property(e => e.Days).HasPrecision(5, 1);
        builder.Property(e => e.Reason).HasMaxLength(500).IsRequired();

        // One entitlement override per employee per year - the check GetLeaveSummary's Entitlement
        // subquery and SetEntitlementHandler's upsert both rely on.
        builder.HasIndex(e => new { e.EmployeeId, e.Year }).IsUnique();

        builder.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
