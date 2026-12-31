using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Notifications.Domain;

namespace Notifications.Infrastructure;

/// <summary>Owns schema <c>ntf</c>. What waits is not here: it is in the modules, and this is only what each person was told.</summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public DbSet<Matter> Matters => Set<Matter>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<CheckState> CheckState => Set<CheckState>();
    public DbSet<Morning> Mornings => Set<Morning>();
    public DbSet<KindStart> KindStarts => Set<KindStart>();
    public DbSet<KindOff> KindsOff => Set<KindOff>();
    public DbSet<KindDays> Days => Set<KindDays>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Push> Pushes => Set<Push>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("ntf");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
