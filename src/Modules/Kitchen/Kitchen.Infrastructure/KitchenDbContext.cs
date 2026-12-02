using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Kitchen.Domain.Deletion;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Seasons;
using Kitchen.Domain.WriteOffs;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>Owns schema <c>kit</c>. Plain <see cref="DbContext"/>, matching
/// <c>InventoryDbContext</c>'s/<c>BeneficiariesDbContext</c>'s own shape - Kitchen owns neither
/// HR nor Identity, so there is no reason to derive <c>IdentityDbContext</c> (that is Hr's own
/// special case, N0's own corrected note).</summary>
internal sealed class KitchenDbContext(DbContextOptions<KitchenDbContext> options) : DbContext(options)
{
    public DbSet<KitchenSite> Kitchens => Set<KitchenSite>();
    public DbSet<KitchenStaff> KitchenStaff => Set<KitchenStaff>();
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<SeasonSponsor> SeasonSponsors => Set<SeasonSponsor>();
    public DbSet<SeasonReportSnapshot> SeasonReportSnapshots => Set<SeasonReportSnapshot>();

    // KV2 (plan §C.2): masters.
    public DbSet<MealCategory> MealCategories => Set<MealCategory>();
    public DbSet<Meal> Meals => Set<Meal>();
    public DbSet<RecipeVersion> RecipeVersions => Set<RecipeVersion>();
    public DbSet<RecipeVersionIngredient> RecipeVersionIngredients => Set<RecipeVersionIngredient>();
    public DbSet<DistributionDestination> DistributionDestinations => Set<DistributionDestination>();

    // KV2: planning.
    public DbSet<SeasonMealPlan> SeasonMealPlans => Set<SeasonMealPlan>();
    public DbSet<SeasonMealPlanHistory> SeasonMealPlanHistory => Set<SeasonMealPlanHistory>();
    public DbSet<OperationalPlan> OperationalPlans => Set<OperationalPlan>();
    public DbSet<OperationalPlanHistory> OperationalPlanHistory => Set<OperationalPlanHistory>();

    // KV2: requests, lines, runs, line materials.
    public DbSet<ProductionRequest> ProductionRequests => Set<ProductionRequest>();
    public DbSet<ProductionLine> ProductionLines => Set<ProductionLine>();
    public DbSet<ProductionLineStatusHistory> ProductionLineStatusHistory => Set<ProductionLineStatusHistory>();
    public DbSet<ProductionLineIngredient> ProductionLineIngredients => Set<ProductionLineIngredient>();
    public DbSet<ProductionRun> ProductionRuns => Set<ProductionRun>();
    public DbSet<ProductionRunLine> ProductionRunLines => Set<ProductionRunLine>();
    public DbSet<LineMaterialMovement> LineMaterialMovements => Set<LineMaterialMovement>();
    public DbSet<LineSnapshot> LineSnapshots => Set<LineSnapshot>();
    public DbSet<ProductionRequestPriceOverride> ProductionRequestPriceOverrides => Set<ProductionRequestPriceOverride>();
    public DbSet<ProductionRequestOtherCost> ProductionRequestOtherCosts => Set<ProductionRequestOtherCost>();
    public DbSet<ProductionRequestCostSheet> ProductionRequestCostSheets => Set<ProductionRequestCostSheet>();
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("kit");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KitchenDbContext).Assembly);

        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }

    /// <summary>SE-A1 (E3): the ONE place a new kitchen document gets its season - every Added
    /// <see cref="ISeasonStamped"/> row is stamped with its kitchen's Active season before the save
    /// (<see cref="SeasonStamping"/>). The create handlers have already refused with
    /// <c>Season.NoActiveSeason</c> when there is none; a system-created row (a delivery from the inbox,
    /// the expiry job's waste, a produced meal batch) stays null if its kitchen has none.</summary>
}
