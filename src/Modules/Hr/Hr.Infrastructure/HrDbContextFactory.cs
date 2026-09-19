using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Hr.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct
/// <see cref="HrDbContext"/> without needing the <c>Api</c> host to exist. The connection string
/// here is never used at runtime.</summary>
internal sealed class HrDbContextFactory : IDesignTimeDbContextFactory<HrDbContext>
{
    public HrDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<HrDbContext> builder = new DbContextOptionsBuilder<HrDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new HrDbContext(builder.Options);
    }
}
