using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Inventory.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct
/// <see cref="InventoryDbContext"/> without needing the <c>Api</c> host to exist. The connection
/// string here is never used at runtime.</summary>
internal sealed class InventoryDbContextFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<InventoryDbContext> builder = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new InventoryDbContext(builder.Options);
    }
}
