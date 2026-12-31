using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Notifications.Domain;

namespace Notifications.Infrastructure.Configurations;

internal sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("Devices");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Ignore(d => d.Address);
        builder.HasMany(d => d.Employees).WithOne().HasForeignKey(e => e.DeviceId);
        builder.HasIndex(d => d.Number).IsUnique();
        // One browser is one device: two with the same address would show each push twice.
        builder.HasIndex(d => d.Endpoint).IsUnique();
    }
}

internal sealed class DeviceEmployeeConfiguration : IEntityTypeConfiguration<DeviceEmployee>
{
    public void Configure(EntityTypeBuilder<DeviceEmployee> builder)
    {
        builder.ToTable("DeviceEmployees");
        builder.HasKey(e => new { e.DeviceId, e.EmployeeId });
        builder.HasIndex(e => e.EmployeeId);
    }
}

internal sealed class PushConfiguration : IEntityTypeConfiguration<Push>
{
    public void Configure(EntityTypeBuilder<Push> builder)
    {
        builder.ToTable("Pushes");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne(p => p.Device).WithMany().HasForeignKey(p => p.DeviceId);
        // A notification that is deleted takes its pushes with it.
        builder.HasOne(p => p.Notification).WithMany().HasForeignKey(p => p.NotificationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => p.NextTryAtUtc).HasFilter("\"NextTryAtUtc\" IS NOT NULL");
    }
}
