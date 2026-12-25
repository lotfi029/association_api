using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Kitchen.Domain.Deletion;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Settings;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>Owns schema <c>kit</c>. Plain <see cref="DbContext"/>, matching
/// <c>InventoryDbContext</c>'s/<c>BeneficiariesDbContext</c>'s own shape - Kitchen owns neither
/// HR nor Identity, so there is no reason to derive <c>IdentityDbContext</c> (that is Hr's own
/// special case, N0's own corrected note).</summary>
internal sealed class KitchenDbContext(DbContextOptions<KitchenDbContext> options) : DbContext(options)
{
    // PNK (D4): the production settings (one row).
    public DbSet<ProductionSetting> ProductionSettings => Set<ProductionSetting>();
    public DbSet<KitchenWarehouse> KitchenWarehouses => Set<KitchenWarehouse>();

    // KV2 (plan §C.2): masters.
    public DbSet<MealCategory> MealCategories => Set<MealCategory>();
    public DbSet<Meal> Meals => Set<Meal>();
    public DbSet<RecipeVersion> RecipeVersions => Set<RecipeVersion>();
    public DbSet<RecipeVersionIngredient> RecipeVersionIngredients => Set<RecipeVersionIngredient>();

    // KV2 / PNK: lines, runs, line materials.
    public DbSet<ProductionLine> ProductionLines => Set<ProductionLine>();
    public DbSet<ProductionLineStatusHistory> ProductionLineStatusHistory => Set<ProductionLineStatusHistory>();
    public DbSet<ProductionLineIngredient> ProductionLineIngredients => Set<ProductionLineIngredient>();
    public DbSet<ProductionRun> ProductionRuns => Set<ProductionRun>();
    public DbSet<ProductionRunLine> ProductionRunLines => Set<ProductionRunLine>();
    public DbSet<LineMaterialMovement> LineMaterialMovements => Set<LineMaterialMovement>();
    public DbSet<LineSnapshot> LineSnapshots => Set<LineSnapshot>();
    public DbSet<LineOtherCost> LineOtherCosts => Set<LineOtherCost>();
    public DbSet<ProductionExtra> ProductionExtras => Set<ProductionExtra>();
    public DbSet<ProductionExtraStatusHistory> ProductionExtraStatusHistory => Set<ProductionExtraStatusHistory>();

    // KV2: kitchen documents on the V3 kitchen store.
    public DbSet<MaterialRequest> MaterialRequests => Set<MaterialRequest>();
    public DbSet<MaterialRequestLine> MaterialRequestLines => Set<MaterialRequestLine>();
    public DbSet<MaterialWriteOff> MaterialWriteOffs => Set<MaterialWriteOff>();
    public DbSet<MaterialWriteOffLine> MaterialWriteOffLines => Set<MaterialWriteOffLine>();
    public DbSet<KitchenReturn> KitchenReturns => Set<KitchenReturn>();
    public DbSet<KitchenReturnLine> KitchenReturnLines => Set<KitchenReturnLine>();

    // KV2: meals out.
    public DbSet<MealBatch> MealBatches => Set<MealBatch>();
    public DbSet<MealTransaction> MealTransactions => Set<MealTransaction>();
    public DbSet<MealWaste> MealWaste => Set<MealWaste>();
    public DbSet<MealDistribution> MealDistributions => Set<MealDistribution>();
    public DbSet<MealDistributionLine> MealDistributionLines => Set<MealDistributionLine>();
    public DbSet<MealDistributionAllocation> MealDistributionAllocations => Set<MealDistributionAllocation>();

    // KV2 (D8): the delete audit trail.
    public DbSet<DeletionLog> DeletionLog => Set<DeletionLog>();

    // The requests already done, by their Idempotency-Key (KitchenRequestOnce only; never read by a feature).
    public DbSet<HandledRequest> HandledRequests => Set<HandledRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("kit");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KitchenDbContext).Assembly);

        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
