using BuildingBlocks;
using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class LeaveConfiguration : IEntityTypeConfiguration<Leave>
{
    public void Configure(EntityTypeBuilder<Leave> builder)
    {
        builder.ToTable("leaves", t =>
        {
            // CK_Leaves_Decision/HalfDay/Range/Reject - mirrored from schema.generated.sql as
            // raw check constraints, since EF has no fluent API for cross-column CHECKs.
            t.HasCheckConstraint("ck_leaves_decision", "\"Status\" NOT IN (2, 3) OR \"DecidedBy\" IS NOT NULL");
            t.HasCheckConstraint("ck_leaves_half_day", "\"HalfDay\" = 0 OR \"StartDate\" = \"EndDate\"");
            t.HasCheckConstraint("ck_leaves_range", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("ck_leaves_reject", "\"Status\" <> 3 OR \"DecisionReason\" IS NOT NULL");
        });
        builder.ConfigureEntityConventions();

        builder.Property(l => l.HalfDay).HasConversion<byte>();
        builder.Property(l => l.Status).HasConversion<byte>();
        builder.Property(l => l.TotalDays).HasPrecision(5, 1);
        builder.Property(l => l.Reason).HasMaxLength(1000);
        builder.Property(l => l.DecisionReason).HasMaxLength(1000);

        builder.HasIndex(l => l.EmployeeId);
        builder.HasIndex(l => l.Status);

        builder.HasOne(l => l.Employee).WithMany().HasForeignKey(l => l.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.LeaveType).WithMany().HasForeignKey(l => l.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(l => l.RequestedBy).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(l => l.DecidedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
