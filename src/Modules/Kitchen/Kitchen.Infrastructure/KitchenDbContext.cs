using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Stock;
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
    public DbSet<Meal> Meals => Set<Meal>();
    public DbSet<RecipeIngredient> RecipeIngredients => Set<RecipeIngredient>();
    public DbSet<MaterialRequest> MaterialRequests => Set<MaterialRequest>();
    public DbSet<MaterialRequestLine> MaterialRequestLines => Set<MaterialRequestLine>();
    public DbSet<KitchenDelivery> KitchenDeliveries => Set<KitchenDelivery>();
    public DbSet<KitchenDeliveryLine> KitchenDeliveryLines => Set<KitchenDeliveryLine>();
    public DbSet<KitchenStock> KitchenStock => Set<KitchenStock>();
    public DbSet<KitchenStockTransaction> KitchenStockTransactions => Set<KitchenStockTransaction>();
    public DbSet<MaterialWriteOff> MaterialWriteOffs => Set<MaterialWriteOff>();
    public DbSet<MaterialWriteOffLine> MaterialWriteOffLines => Set<MaterialWriteOffLine>();
    public DbSet<ProductionPlan> ProductionPlans => Set<ProductionPlan>();
    public DbSet<ProductionPlanLine> ProductionPlanLines => Set<ProductionPlanLine>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionOrderLine> ProductionOrderLines => Set<ProductionOrderLine>();
    public DbSet<ProductionConsumption> ProductionConsumption => Set<ProductionConsumption>();
    public DbSet<MealBatch> MealBatches => Set<MealBatch>();
    public DbSet<MealTransaction> MealTransactions => Set<MealTransaction>();
    public DbSet<MealDistribution> MealDistributions => Set<MealDistribution>();
    public DbSet<MealDistributionLine> MealDistributionLines => Set<MealDistributionLine>();
    public DbSet<MealDistributionAllocation> MealDistributionAllocations => Set<MealDistributionAllocation>();
    public DbSet<MealWaste> MealWaste => Set<MealWaste>();
    public DbSet<KitchenMaterialReturn> KitchenMaterialReturns => Set<KitchenMaterialReturn>();
    public DbSet<KitchenMaterialReturnLine> KitchenMaterialReturnLines => Set<KitchenMaterialReturnLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("kit");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KitchenDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
