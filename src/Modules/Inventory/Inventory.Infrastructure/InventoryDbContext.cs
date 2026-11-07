using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Batches;
using Inventory.Domain.Distribution;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Lending;
using Inventory.Domain.Lookups;
using Inventory.Domain.Products;
using Inventory.Domain.Receiving;
using Inventory.Domain.Returns;
using Inventory.Domain.Stock;
using Inventory.Domain.Transfers;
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
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<ContributionKind> ContributionKinds => Set<ContributionKind>();

    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<WarehouseKeeper> WarehouseKeepers => Set<WarehouseKeeper>();

    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductStockLevel> ProductStockLevels => Set<ProductStockLevel>();

    public DbSet<ProductBatch> ProductBatches => Set<ProductBatch>();

    public DbSet<Inventory.Domain.Stock.Stock> Stock => Set<Inventory.Domain.Stock.Stock>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();

    public DbSet<StockReceipt> StockReceipts => Set<StockReceipt>();
    public DbSet<StockReceiptItem> StockReceiptItems => Set<StockReceiptItem>();

    public DbSet<Inventory.Domain.Distribution.Distribution> Distributions => Set<Inventory.Domain.Distribution.Distribution>();
    public DbSet<DistributionItem> DistributionItems => Set<DistributionItem>();
    public DbSet<DistributionProofFile> DistributionProofFiles => Set<DistributionProofFile>();

    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferItem> StockTransferItems => Set<StockTransferItem>();

    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockAdjustmentItem> StockAdjustmentItems => Set<StockAdjustmentItem>();

    public DbSet<StockReturn> StockReturns => Set<StockReturn>();
    public DbSet<StockReturnItem> StockReturnItems => Set<StockReturnItem>();

    // Kitchen K1 (D-KIT-10, D-KIT-17/18): KitchenId/RequestId/SourceReturnId are bare Guids into
    // Kitchen's own kit schema - no navigation, mirroring FR-INT-INV-001's own cross-module rule.
    public DbSet<KitchenIssue> KitchenIssues => Set<KitchenIssue>();
    public DbSet<KitchenIssueItem> KitchenIssueItems => Set<KitchenIssueItem>();
    public DbSet<KitchenReturnReceipt> KitchenReturnReceipts => Set<KitchenReturnReceipt>();
    public DbSet<KitchenReturnReceiptItem> KitchenReturnReceiptItems => Set<KitchenReturnReceiptItem>();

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
