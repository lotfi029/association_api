using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Beneficiaries.Infrastructure;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can construct
/// <see cref="BeneficiariesDbContext"/> without needing the <c>Api</c> host to exist. The
/// connection string here is never used at runtime - see <c>SuppliersDbContextFactory</c>'s own
/// doc comment (INV-FIX-7/R5) for why an env-var override does not work here either.</summary>
internal sealed class BeneficiariesDbContextFactory : IDesignTimeDbContextFactory<BeneficiariesDbContext>
{
    public BeneficiariesDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<BeneficiariesDbContext> builder = new DbContextOptionsBuilder<BeneficiariesDbContext>()
            .UseNpgsql("Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=postgres");

        return new BeneficiariesDbContext(builder.Options);
    }
}
