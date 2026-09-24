using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Suppliers.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct
/// <see cref="SuppliersDbContext"/> without needing the <c>Api</c> host to exist. The connection
/// string here is never used at runtime. INV-FIX-7/R5's own recorded finding applies here too: this
/// factory does NOT read <c>ConnectionStrings__DefaultConnection</c> from the environment - it
/// always targets the real dev database, by design (matching every other module's identical
/// factory) - use a schema-only <c>pg_dump -s</c> into a scratch database instead of an env-var
/// override for any scratch-database migration work against this context.</summary>
internal sealed class SuppliersDbContextFactory : IDesignTimeDbContextFactory<SuppliersDbContext>
{
    public SuppliersDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<SuppliersDbContext> builder = new DbContextOptionsBuilder<SuppliersDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new SuppliersDbContext(builder.Options);
    }
}
