using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class LeaveDayConfiguration : IEntityTypeConfiguration<LeaveDay>
{
    public void Configure(EntityTypeBuilder<LeaveDay> builder)
    {
        builder.ToTable("leave_days");
        builder.HasKey(d => new { d.LeaveId, d.LeaveDate });

        builder.Property(d => d.Status).HasConversion<byte>();

        // FR-LVE-006's real backstop: one row per calendar day, unique only while the row is
        // still Pending/Approved - a Rejected/Cancelled row falls outside the filter and stops
        // blocking anything, while staying present as history (BR-007).
        builder.HasIndex(d => new { d.EmployeeId, d.LeaveDate })
            .IsUnique()
            .HasFilter($"\"{nameof(LeaveDay.Status)}\" IN ({(byte)LeaveStatus.Pending}, {(byte)LeaveStatus.Approved})");

        builder.HasOne<Leave>().WithMany().HasForeignKey(d => d.LeaveId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Employee>().WithMany().HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
