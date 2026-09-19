using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class LeaveBalanceConfiguration : IEntityTypeConfiguration<LeaveBalance>
{
    public void Configure(EntityTypeBuilder<LeaveBalance> builder)
    {
        builder.ToTable("leave_balances");
        builder.HasKey(b => new { b.EmployeeId, b.LeaveTypeId, b.Year });

        builder.Property(b => b.EntitledDays).HasPrecision(5, 1);
        builder.Property(b => b.UsedDays).HasPrecision(5, 1);
        builder.Property(b => b.Reason).HasMaxLength(500);

        builder.HasOne<Employee>().WithMany().HasForeignKey(b => b.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LeaveType>().WithMany().HasForeignKey(b => b.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}
