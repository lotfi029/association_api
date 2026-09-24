using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// split-sup-ben Phase 2. Owns schema <c>ben</c>. Plain <see cref="DbContext"/>, matching
/// <c>InventoryDbContext</c>'s own N0-era shape. Empty for now - Phase 4 moves
/// <c>Beneficiary</c>/<c>BeneficiaryNeed</c>/<c>SocialStatus</c>/<c>CaseType</c> and their own
/// <c>DbSet</c>s in, along with the <c>ben_number_seq</c> sequence (Phase 0's own C7 finding: not
/// column-owned, so no <c>HasSequence</c> declaration is needed here even after the move - it is
/// read purely through raw ADO.NET, never through this model).
/// </summary>
internal sealed class BeneficiariesDbContext(DbContextOptions<BeneficiariesDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("ben");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BeneficiariesDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
