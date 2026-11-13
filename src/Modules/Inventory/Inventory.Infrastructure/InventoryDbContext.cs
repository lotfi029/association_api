using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Inventory.Domain.Batches;
using Inventory.Domain.Items;
using Inventory.Domain.Lending;
using Inventory.Domain.Lookups;
using Inventory.Domain.Stock;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// Owns schema <c>inv</c>. Plain <see cref="DbContext"/>, not <c>IdentityDbContext</c> -
/// <c>HrDbContext</c>'s own base type is Hr's special case for owning Identity (Association's D4),
/// not a pattern for a second module to copy. N1: the whole schema, 26 tables, before any
/// behaviour - every handler in every later session reaches these through this context directly
/// (no repository pattern, CLAUDE.md's own rule).
/// <para>
/// <b>split-sup-ben Phase 3:</b> <c>Suppliers</c>/<c>SupplierProducts</c> moved out to their own
/// module and schema (<c>sup</c>) - the <c>SPLITSUP</c> migration moves the tables, drops the
/// cross-schema foreign keys that used to point at them, and this context's own <c>DbSet</c>s for
/// both were removed. Cross-module reads go through <c>Suppliers.Contracts.ISupplierDirectory</c>/
/// <c>ISupplierCatalogue</c> now.
/// </para>
/// <para>
/// <b>split-sup-ben Phase 4:</b> <c>Beneficiaries</c>/<c>BeneficiaryNeeds</c>/<c>SocialStatuses</c>/
/// <c>CaseTypes</c> moved out the same way, to schema <c>ben</c> (<c>SPLITBEN</c>). Cross-module
/// reads go through <c>Beneficiaries.Contracts.IFamilyDirectory</c> now. BS-A1: the Needs
/// feature (the need reader, the entitlement evaluator and its enums) was removed.
/// </para>
/// </summary>
internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();
    public DbSet<ItemGroup> ItemGroups => Set<ItemGroup>();
    public DbSet<ContributionKind> ContributionKinds => Set<ContributionKind>();

    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<WarehouseKeeper> WarehouseKeepers => Set<WarehouseKeeper>();

    public DbSet<Item> Items => Set<Item>();
    public DbSet<ItemReorderLevel> ItemReorderLevels => Set<ItemReorderLevel>();
    public DbSet<ItemAttribute> ItemAttributes => Set<ItemAttribute>();
    public DbSet<ItemAttributeValue> ItemAttributeValues => Set<ItemAttributeValue>();
    public DbSet<ItemTemplateAttribute> ItemTemplateAttributes => Set<ItemTemplateAttribute>();
    public DbSet<ItemVariantAttribute> ItemVariantAttributes => Set<ItemVariantAttribute>();
    public DbSet<UomConversion> UomConversions => Set<UomConversion>();
    public DbSet<ItemUom> ItemUoms => Set<ItemUom>();

    public DbSet<ProductBatch> ProductBatches => Set<ProductBatch>();

    public DbSet<Inventory.Domain.Stock.Stock> Stock => Set<Inventory.Domain.Stock.Stock>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();

    // INV2-S5: the nine old document tables live in inv_legacy (D9) and are no longer mapped.

    // INV2 (plan §2.1): the unified movement document, the count, and generic attachments.
    public DbSet<Inventory.Domain.StockEntries.StockEntry> StockEntries => Set<Inventory.Domain.StockEntries.StockEntry>();
    public DbSet<Inventory.Domain.StockEntries.StockEntryItem> StockEntryItems => Set<Inventory.Domain.StockEntries.StockEntryItem>();
    public DbSet<Inventory.Domain.StockCounts.StockCount> StockCounts => Set<Inventory.Domain.StockCounts.StockCount>();
    public DbSet<Inventory.Domain.StockCounts.StockCountItem> StockCountItems => Set<Inventory.Domain.StockCounts.StockCountItem>();
    public DbSet<Inventory.Domain.Attachments.Attachment> Attachments => Set<Inventory.Domain.Attachments.Attachment>();

    public DbSet<Inventory.Domain.Settings.Setting> Settings => Set<Inventory.Domain.Settings.Setting>();

    public DbSet<Inventory.Domain.Purchasing.PurchaseOrder> PurchaseOrders => Set<Inventory.Domain.Purchasing.PurchaseOrder>();

    public DbSet<Inventory.Domain.Purchasing.PurchaseOrderLine> PurchaseOrderLines => Set<Inventory.Domain.Purchasing.PurchaseOrderLine>();

    // LR (plan §4.2): lending & retirement. Units change only through LendableUnitWriter (one CAS + one event row).
    public DbSet<LendableUnit> LendableUnits => Set<LendableUnit>();
    public DbSet<LendableUnitEvent> LendableUnitEvents => Set<LendableUnitEvent>();
    public DbSet<Inventory.Domain.Lending.Lending> Lendings => Set<Inventory.Domain.Lending.Lending>();
    public DbSet<LendingItem> LendingItems => Set<LendingItem>();
    public DbSet<LendingPeriodChange> LendingPeriodChanges => Set<LendingPeriodChange>();
    public DbSet<LendingReturn> LendingReturns => Set<LendingReturn>();
    public DbSet<LendingReturnItem> LendingReturnItems => Set<LendingReturnItem>();
    public DbSet<RetirementRequest> RetirementRequests => Set<RetirementRequest>();
    public DbSet<RetirementRequestItem> RetirementRequestItems => Set<RetirementRequestItem>();
    public DbSet<LendingAttachment> LendingAttachments => Set<LendingAttachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("inv");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
