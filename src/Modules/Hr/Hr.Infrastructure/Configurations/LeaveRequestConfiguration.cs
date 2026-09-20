using BuildingBlocks;
using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

/// <summary>LEAVE-2. Replaces the deleted <c>LeaveConfiguration</c>/<c>LeaveDayConfiguration</c> -
/// no per-day rows anymore; the C6 overlap guarantee moves to two <c>EXCLUDE</c> constraints added
/// by raw SQL in the migration itself (EF Core has no fluent API for a GiST exclusion constraint),
/// not to anything mapped here.</summary>
internal sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("leave_requests", t =>
        {
            t.HasCheckConstraint("ck_leave_requests_range", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("ck_leave_requests_decision", "\"Status\" = 1 OR \"DecidedBy\" IS NOT NULL");
            t.HasCheckConstraint("ck_leave_requests_reject", "\"Status\" <> 3 OR \"DecisionReason\" IS NOT NULL");
            t.HasCheckConstraint(
                "ck_leave_requests_hourly_shape",
                "(\"Kind\" = 3 AND \"StartDate\" = \"EndDate\" AND \"StartTime\" IS NOT NULL AND \"EndTime\" IS NOT NULL) "
                + "OR (\"Kind\" <> 3 AND \"StartTime\" IS NULL AND \"EndTime\" IS NULL)");
        });
        builder.ConfigureEntityConventions();

        builder.Property(r => r.Kind).HasConversion<byte>();
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.Days).HasPrecision(5, 1);
        builder.Property(r => r.Hours).HasPrecision(4, 1);
        builder.Property(r => r.Reason).HasMaxLength(1000);
        builder.Property(r => r.DecisionReason).HasMaxLength(1000);

        // C7/W2: serves the summary query's three kind/status/date-range aggregates (annual used,
        // unpaid days, permission hours) with EmployeeId/Kind/Status as equality prefixes and
        // StartDate as the trailing range column.
        builder.HasIndex(r => new { r.EmployeeId, r.Kind, r.Status, r.StartDate });

        // Serves PendingCount (no Kind filter) and the overlap pre-check.
        builder.HasIndex(r => new { r.EmployeeId, r.Status });

        builder.HasOne(r => r.Employee).WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(r => r.RequestedBy).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(r => r.DecidedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
