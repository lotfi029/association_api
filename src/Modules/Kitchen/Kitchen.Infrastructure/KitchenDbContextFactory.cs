using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kitchen.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct
/// <see cref="KitchenDbContext"/> without needing the <c>Api</c> host to exist. The connection
/// string here is never used at runtime - see <c>SuppliersDbContextFactory</c>'s own doc comment
/// (INV-FIX-7/R5) for why an env-var override does not work here either (F2 was skipped for this
/// branch, per the plan's own pre-flight note).</summary>
internal sealed class KitchenDbContextFactory : IDesignTimeDbContextFactory<KitchenDbContext>
{
    public KitchenDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<KitchenDbContext> builder = new DbContextOptionsBuilder<KitchenDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new KitchenDbContext(builder.Options);
    }
}
