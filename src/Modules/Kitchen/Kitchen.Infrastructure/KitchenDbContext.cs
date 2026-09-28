using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Seasons;
using Kitchen.Domain.Stock;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure.Seasons;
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
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<SeasonSponsor> SeasonSponsors => Set<SeasonSponsor>();
    public DbSet<SeasonReportSnapshot> SeasonReportSnapshots => Set<SeasonReportSnapshot>();
    public DbSet<IngredientPrice> IngredientPrices => Set<IngredientPrice>();
    public DbSet<MealCostExtra> MealCostExtras => Set<MealCostExtra>();
    public DbSet<MealStandardCost> MealStandardCosts => Set<MealStandardCost>();
    public DbSet<ProductionOrderExtra> ProductionOrderExtras => Set<ProductionOrderExtra>();
    public DbSet<DonationQuote> DonationQuotes => Set<DonationQuote>();
    public DbSet<DonationQuoteLine> DonationQuoteLines => Set<DonationQuoteLine>();
    public DbSet<ProductionOrderRequest> ProductionOrderRequests => Set<ProductionOrderRequest>();
    public DbSet<ProductionOrderPurchaseShare> ProductionOrderPurchaseShares => Set<ProductionOrderPurchaseShare>();
    public DbSet<ProductionOrderStatusHistory> ProductionOrderStatusHistory => Set<ProductionOrderStatusHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("kit");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KitchenDbContext).Assembly);

        // SE-A1 (N3): every season-stamped header gets the same nullable, indexed FK to Seasons -
        // configured once here rather than in nine configurations.
        foreach (Type stamped in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType)
            .Where(t => typeof(ISeasonStamped).IsAssignableFrom(t)).ToList())
        {
            modelBuilder.Entity(stamped).HasIndex(nameof(ISeasonStamped.SeasonId));
            modelBuilder.Entity(stamped).HasOne(typeof(Season)).WithMany()
                .HasForeignKey(nameof(ISeasonStamped.SeasonId)).OnDelete(DeleteBehavior.Restrict);
        }

        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }

    /// <summary>SE-A1 (E3): the ONE place a new kitchen document gets its season - every Added
    /// <see cref="ISeasonStamped"/> row is stamped with its kitchen's Active season before the save
    /// (<see cref="SeasonStamping"/>). The create handlers have already refused with
    /// <c>Season.NoActiveSeason</c> when there is none; a system-created row (a delivery from the inbox,
    /// the expiry job's waste, a produced meal batch) stays null if its kitchen has none.</summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await SeasonStamping.StampAddedAsync(this, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
