using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Finance.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct <see cref="FinanceDbContext"/> without the
/// <c>Api</c> host. The connection string here is never used at runtime, and - like every other module's factory - it
/// ignores a <c>ConnectionStrings__DefaultConnection</c> override (INV-FIX-7a/R5): a scratch database is built from
/// <c>dotnet ef migrations script --idempotent</c> + psql instead.</summary>
internal sealed class FinanceDbContextFactory : IDesignTimeDbContextFactory<FinanceDbContext>
{
    public FinanceDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<FinanceDbContext> builder = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new FinanceDbContext(builder.Options);
    }
}
