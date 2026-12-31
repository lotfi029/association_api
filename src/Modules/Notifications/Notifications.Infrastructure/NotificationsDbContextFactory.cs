using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Notifications.Infrastructure;

/// <summary>Design-time only, for <c>dotnet ef migrations</c>. The connection string is never used at runtime; like every other module's
/// factory it names the dev database.</summary>
internal sealed class NotificationsDbContextFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<NotificationsDbContext> builder = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new NotificationsDbContext(builder.Options);
    }
}
