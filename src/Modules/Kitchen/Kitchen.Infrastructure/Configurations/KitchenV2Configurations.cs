using BuildingBlocks;
using Kitchen.Domain.Deletion;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Domain.Returns;
using Kitchen.Domain.Seasons;
using Kitchen.Domain.WriteOffs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>KV2 (plan §C.2): the rebuilt `kit` model. Every header carries KitchenId + a non-null SeasonId (FKs Restrict -
/// the delete engine removes leaves first). Item / warehouse / supplier / employee ids are bare Guids (G-7).</summary>
internal static class KitchenV2Model
{
    public static void Header<T>(EntityTypeBuilder<T> b, string numberProperty = "Number")
        where T : class, IKitchenScoped
    {
        b.HasOne<KitchenSite>().WithMany().HasForeignKey(x => x.KitchenId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.KitchenId);
        b.HasIndex(x => x.SeasonId);
        if (b.Metadata.FindProperty(numberProperty) is not null)
        {
            b.Property<string>(numberProperty).HasMaxLength(20).IsRequired();
            b.HasIndex(numberProperty).IsUnique();
        }

        b.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MealCategoryConfiguration : IEntityTypeConfiguration<MealCategory>
{
    public void Configure(EntityTypeBuilder<MealCategory> b)
    {
        b.ToTable("MealCategories");
        b.ConfigureEntityConventions();
        b.Property(x => x.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        b.HasIndex(x => x.NameAr).IsUnique();
        b.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class DistributionDestinationConfiguration : IEntityTypeConfiguration<DistributionDestination>
{
    public void Configure(EntityTypeBuilder<DistributionDestination> b)
    {
        b.ToTable("DistributionDestinations", t => t.HasCheckConstraint("CK_DistributionDestinations_Type", "\"Type\" BETWEEN 1 AND 5"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Type).HasConversion<byte>();
        b.Property(x => x.NameAr).HasMaxLength(200).IsRequired().UseCollation("ar_eg_icu");
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Contact).HasMaxLength(150);
        b.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MealConfiguration : IEntityTypeConfiguration<Meal>
{
    public void Configure(EntityTypeBuilder<Meal> b)
    {
        b.ToTable("Meals", t =>
        {
            t.HasCheckConstraint("CK_Meals_ShelfLife", "\"ShelfLifeHours\" > 0");
            t.HasCheckConstraint("CK_Meals_ShelfLifeUnit", "\"ShelfLifeUnit\" BETWEEN 1 AND 2");
        });
        b.ConfigureEntityConventions();
        b.Property(x => x.Code).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        b.Property(x => x.UnitLabel).HasMaxLength(50).IsRequired();
        b.Property(x => x.ShelfLifeUnit).HasConversion<byte>();
        b.Property(x => x.Description).HasMaxLength(1000);
        b.HasOne<MealCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.CategoryId);
        b.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class RecipeVersionConfiguration : IEntityTypeConfiguration<RecipeVersion>
{
    public void Configure(EntityTypeBuilder<RecipeVersion> b)
    {
        b.ToTable("RecipeVersions", t =>
        {
            t.HasCheckConstraint("CK_RecipeVersions_Mode", "\"Mode\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_RecipeVersions_Yield", "\"YieldServings\" > 0 AND (\"Mode\" = 2 OR \"YieldServings\" = 1)");
        });
        b.ConfigureEntityConventions();
        b.Property(x => x.Code).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        b.Property(x => x.Mode).HasConversion<byte>();
        b.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.MealId, x.Version }).IsUnique();

        // RC-1: one current (active) version per meal.
        b.HasIndex(x => x.MealId, "UX_RecipeVersions_CurrentPerMeal").IsUnique().HasFilter("\"IsActive\"");
        b.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class RecipeVersionIngredientConfiguration : IEntityTypeConfiguration<RecipeVersionIngredient>
{
    public void Configure(EntityTypeBuilder<RecipeVersionIngredient> b)
    {
        b.ToTable("RecipeVersionIngredients", t => t.HasCheckConstraint("CK_RecipeVersionIngredients_Qty", "\"Qty\" > 0 AND \"ConversionFactor\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Qty).HasPrecision(18, 6);
        b.Property(x => x.ConversionFactor).HasPrecision(18, 6);
        b.Property(x => x.Notes).HasMaxLength(300);
        b.Ignore(x => x.StockQty);
        b.HasOne<RecipeVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.VersionId, x.ItemId }).IsUnique();
    }
}

internal sealed class SeasonMealPlanConfiguration : IEntityTypeConfiguration<SeasonMealPlan>
{
    public void Configure(EntityTypeBuilder<SeasonMealPlan> b)
    {
        b.ToTable("SeasonMealPlans", t => t.HasCheckConstraint("CK_SeasonMealPlans_Target", "\"Target\" IS NULL OR \"Target\" > 0"));
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.SeasonId, x.MealId }).IsUnique();
    }
}

internal sealed class SeasonMealPlanHistoryConfiguration : IEntityTypeConfiguration<SeasonMealPlanHistory>
{
    public void Configure(EntityTypeBuilder<SeasonMealPlanHistory> b)
    {
        b.ToTable("SeasonMealPlanHistory");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Action).HasMaxLength(30).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(500);
        b.HasOne<SeasonMealPlan>().WithMany().HasForeignKey(x => x.MealPlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.MealPlanId);
    }
}

internal sealed class OperationalPlanConfiguration : IEntityTypeConfiguration<OperationalPlan>
{
    public void Configure(EntityTypeBuilder<OperationalPlan> b)
    {
        b.ToTable("OperationalPlans", t =>
        {
            t.HasCheckConstraint("CK_OperationalPlans_Dates", "\"ToDate\" >= \"FromDate\"");
            t.HasCheckConstraint("CK_OperationalPlans_Qty", "\"PlannedQty\" > 0");
            t.HasCheckConstraint("CK_OperationalPlans_Status", "\"Status\" BETWEEN 1 AND 6");
            t.HasCheckConstraint("CK_OperationalPlans_MissedReason", "\"MissedReason\" IS NULL OR \"MissedReason\" BETWEEN 1 AND 9");
        });
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.MissedReason).HasConversion<byte?>();
        b.Property(x => x.MissedReasonText).HasMaxLength(500);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.IsOpen);
        b.HasOne<SeasonMealPlan>().WithMany().HasForeignKey(x => x.MealPlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.MealPlanId);
        b.HasIndex(x => new { x.Status, x.ToDate });
    }
}

internal sealed class OperationalPlanHistoryConfiguration : IEntityTypeConfiguration<OperationalPlanHistory>
{
    public void Configure(EntityTypeBuilder<OperationalPlanHistory> b)
    {
        b.ToTable("OperationalPlanHistory");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.FromStatus).HasConversion<byte?>();
        b.Property(x => x.ToStatus).HasConversion<byte>();
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasOne<OperationalPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PlanId);
    }
}

internal sealed class ProductionRequestConfiguration : IEntityTypeConfiguration<ProductionRequest>
{
    public void Configure(EntityTypeBuilder<ProductionRequest> b)
    {
        b.ToTable("ProductionRequests", t => t.HasCheckConstraint("CK_ProductionRequests_Period", "\"PeriodTo\" IS NULL OR \"PeriodFrom\" IS NULL OR \"PeriodTo\" >= \"PeriodFrom\""));
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.NameAr).HasMaxLength(ProductionRequest.NameMaxLength).IsRequired().UseCollation("ar_eg_icu");
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => x.SponsorSupplierId);
    }
}

internal sealed class ProductionLineConfiguration : IEntityTypeConfiguration<ProductionLine>
{
    public void Configure(EntityTypeBuilder<ProductionLine> b)
    {
        b.ToTable("ProductionLines", t =>
        {
            t.HasCheckConstraint("CK_ProductionLines_Servings", "\"PlannedServings\" > 0 AND \"ProducedServings\" >= 0");
            t.HasCheckConstraint("CK_ProductionLines_Status", "\"Status\" BETWEEN 1 AND 11");
        });
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.NameAr).HasMaxLength(ProductionLine.NameMaxLength).UseCollation("ar_eg_icu");
        b.Property(x => x.ClosedReason).HasMaxLength(500);
        b.Property(x => x.EstCost).HasPrecision(18, 2);
        b.Property(x => x.EstPerServing).HasPrecision(18, 4);
        b.Ignore(x => x.IsOpen);
        b.Ignore(x => x.IsApproved);
        b.Ignore(x => x.OpenServings);
        b.HasOne<ProductionRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SeasonMealPlan>().WithMany().HasForeignKey(x => x.MealPlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OperationalPlan>().WithMany().HasForeignKey(x => x.OperationalPlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RecipeVersion>().WithMany().HasForeignKey(x => x.RecipeVersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestId);
        b.HasIndex(x => x.MealId);
        b.HasIndex(x => x.MealPlanId);
        b.HasIndex(x => x.OperationalPlanId);
        b.HasIndex(x => x.RecipeVersionId);
        b.HasIndex(x => x.SponsorSupplierId);
        b.HasIndex(x => new { x.Status, x.PlannedDate });
    }
}

internal sealed class ProductionLineStatusHistoryConfiguration : IEntityTypeConfiguration<ProductionLineStatusHistory>
{
    public void Configure(EntityTypeBuilder<ProductionLineStatusHistory> b)
    {
        b.ToTable("ProductionLineStatusHistory");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.FromStatus).HasConversion<byte?>();
        b.Property(x => x.ToStatus).HasConversion<byte>();
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
    }
}

internal sealed class ProductionLineIngredientConfiguration : IEntityTypeConfiguration<ProductionLineIngredient>
{
    public void Configure(EntityTypeBuilder<ProductionLineIngredient> b)
    {
        b.ToTable("ProductionLineIngredients", t => t.HasCheckConstraint("CK_ProductionLineIngredients_Qty", "\"PlannedTotal\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.PlannedPerServing).HasPrecision(18, 6);
        b.Property(x => x.PlannedTotal).HasPrecision(18, 3);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.ExtraId);
    }
}

internal sealed class ProductionRunConfiguration : IEntityTypeConfiguration<ProductionRun>
{
    public void Configure(EntityTypeBuilder<ProductionRun> b)
    {
        b.ToTable("ProductionRuns", t =>
        {
            t.HasCheckConstraint("CK_ProductionRuns_Servings", "\"Servings\" > 0");
            t.HasCheckConstraint("CK_ProductionRuns_Times", "\"EndAtUtc\" > \"StartAtUtc\"");
        });
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.Cost).HasPrecision(18, 2);
        b.Property(x => x.WasteCost).HasPrecision(18, 2);
        b.Property(x => x.SiDocumentNumber).HasMaxLength(30);
        b.Property(x => x.SaDocumentNumber).HasMaxLength(30);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Ignore(x => x.Hours);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.RunDate);
    }
}

internal sealed class ProductionRunLineConfiguration : IEntityTypeConfiguration<ProductionRunLine>
{
    public void Configure(EntityTypeBuilder<ProductionRunLine> b)
    {
        b.ToTable("ProductionRunLines", t => t.HasCheckConstraint("CK_ProductionRunLines_Qty", "\"Consumed\" >= 0 AND \"Wasted\" >= 0 AND \"FromShared\" >= 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Planned).HasPrecision(18, 3);
        b.Property(x => x.Consumed).HasPrecision(18, 3);
        b.Property(x => x.Wasted).HasPrecision(18, 3);
        b.Property(x => x.FromShared).HasPrecision(18, 3);
        b.Property(x => x.Rate).HasPrecision(18, 6);
        b.Property(x => x.VarianceReason).HasMaxLength(500);
        b.HasOne<ProductionRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RunId, x.ItemId }).IsUnique();
    }
}

internal sealed class LineMaterialMovementConfiguration : IEntityTypeConfiguration<LineMaterialMovement>
{
    public void Configure(EntityTypeBuilder<LineMaterialMovement> b)
    {
        b.ToTable("LineMaterialMovements", t =>
        {
            t.HasCheckConstraint("CK_LineMaterialMovements_Qty", "\"Qty\" > 0");
            t.HasCheckConstraint("CK_LineMaterialMovements_Kind", "\"Kind\" BETWEEN 1 AND 7");
        });
        b.ConfigureEntityConventions();
        b.Property(x => x.Kind).HasConversion<byte>();
        b.Property(x => x.Qty).HasPrecision(18, 3);
        b.Property(x => x.Value).HasPrecision(18, 2);
        b.Property(x => x.InvDocumentNumber).HasMaxLength(30);
        b.Property(x => x.SourceType).HasMaxLength(40);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.LineId, x.ItemId });
        b.HasIndex(x => new { x.KitchenId, x.ItemId });
        b.HasIndex(x => x.InvDocumentId);
        b.HasIndex(x => new { x.SourceType, x.SourceId });
    }
}

internal sealed class LineSnapshotConfiguration : IEntityTypeConfiguration<LineSnapshot>
{
    public void Configure(EntityTypeBuilder<LineSnapshot> b)
    {
        b.ToTable("LineSnapshots");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Json).HasColumnType("jsonb").IsRequired();
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId).IsUnique();
    }
}

internal sealed class ProductionRequestPriceOverrideConfiguration : IEntityTypeConfiguration<ProductionRequestPriceOverride>
{
    public void Configure(EntityTypeBuilder<ProductionRequestPriceOverride> b)
    {
        b.ToTable("ProductionRequestPriceOverrides", t => t.HasCheckConstraint("CK_ProductionRequestPriceOverrides_Price", "\"Price\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Price).HasPrecision(18, 6);
        b.Property(x => x.Note).HasMaxLength(ProductionRequestPriceOverride.NoteMaxLength);
        b.HasOne<ProductionRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RequestId, x.ItemId }).IsUnique();
    }
}

internal sealed class ProductionRequestOtherCostConfiguration : IEntityTypeConfiguration<ProductionRequestOtherCost>
{
    public void Configure(EntityTypeBuilder<ProductionRequestOtherCost> b)
    {
        b.ToTable("ProductionRequestOtherCosts", t => t.HasCheckConstraint(
            "CK_ProductionRequestOtherCosts_Amounts", "\"UnitAmount\" > 0 AND \"Quantity\" > 0 AND \"Total\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.NameAr).HasMaxLength(ProductionRequestOtherCost.NameMaxLength).IsRequired();
        b.Property(x => x.UnitAmount).HasPrecision(18, 2);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.Total).HasPrecision(18, 2);
        b.Property(x => x.Note).HasMaxLength(ProductionRequestOtherCost.NoteMaxLength);
        b.HasOne<ProductionRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestId);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.ExpenseId).IsUnique();
    }
}

internal sealed class ProductionRequestCostSheetConfiguration : IEntityTypeConfiguration<ProductionRequestCostSheet>
{
    public void Configure(EntityTypeBuilder<ProductionRequestCostSheet> b)
    {
        b.ToTable("ProductionRequestCostSheets");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Json).HasColumnType("jsonb").IsRequired();
        b.HasOne<ProductionRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestId).IsUnique();
    }
}

internal sealed class MaterialRequestConfiguration : IEntityTypeConfiguration<MaterialRequest>
{
    public void Configure(EntityTypeBuilder<MaterialRequest> b)
    {
        b.ToTable("MaterialRequests", t => t.HasCheckConstraint("CK_MaterialRequests_Status", "\"Status\" BETWEEN 1 AND 7"));
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.TransferDocumentNumber).HasMaxLength(30);
        b.Property(x => x.RejectReason).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Ignore(x => x.IsOpen);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.ExtraId);
        b.HasIndex(x => x.TransferDocumentId);
        b.HasIndex(x => x.PurchaseOrderId);
    }
}

internal sealed class MaterialRequestLineConfiguration : IEntityTypeConfiguration<MaterialRequestLine>
{
    public void Configure(EntityTypeBuilder<MaterialRequestLine> b)
    {
        b.ToTable("MaterialRequestLines", t => t.HasCheckConstraint(
            "CK_MaterialRequestLines_Qty",
            "\"RequestedQty\" >= 0 AND \"PurchaseQty\" >= 0 AND \"RequestedQty\" + \"PurchaseQty\" > 0 AND \"ReceivedQty\" >= 0 AND \"PurchaseReceivedQty\" >= 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.RequestedQty).HasPrecision(18, 3);
        b.Property(x => x.ReceivedQty).HasPrecision(18, 3);
        b.Property(x => x.PurchaseQty).HasPrecision(18, 3);
        b.Property(x => x.PurchaseReceivedQty).HasPrecision(18, 3);
        b.HasOne<MaterialRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RequestId, x.ItemId }).IsUnique();
    }
}

internal sealed class MaterialWriteOffConfiguration : IEntityTypeConfiguration<MaterialWriteOff>
{
    public void Configure(EntityTypeBuilder<MaterialWriteOff> b)
    {
        b.ToTable("MaterialWriteOffs");
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Reason).HasConversion<byte>();
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.SaDocumentNumber).HasMaxLength(30);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
    }
}

internal sealed class MaterialWriteOffLineConfiguration : IEntityTypeConfiguration<MaterialWriteOffLine>
{
    public void Configure(EntityTypeBuilder<MaterialWriteOffLine> b)
    {
        b.ToTable("MaterialWriteOffLines", t => t.HasCheckConstraint("CK_MaterialWriteOffLines_Qty", "\"Qty\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Qty).HasPrecision(18, 3);
        b.Property(x => x.Value).HasPrecision(18, 2);
        b.HasOne<MaterialWriteOff>().WithMany().HasForeignKey(x => x.WriteOffId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.WriteOffId, x.ItemId }).IsUnique();
    }
}

internal sealed class KitchenReturnConfiguration : IEntityTypeConfiguration<KitchenReturn>
{
    public void Configure(EntityTypeBuilder<KitchenReturn> b)
    {
        b.ToTable("KitchenReturns");
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.TransferDocumentNumber).HasMaxLength(30);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.TransferDocumentId);
    }
}

internal sealed class KitchenReturnLineConfiguration : IEntityTypeConfiguration<KitchenReturnLine>
{
    public void Configure(EntityTypeBuilder<KitchenReturnLine> b)
    {
        b.ToTable("KitchenReturnLines", t => t.HasCheckConstraint("CK_KitchenReturnLines_Qty", "\"Qty\" > 0"));
        b.ConfigureEntityConventions();
        b.Property(x => x.Qty).HasPrecision(18, 3);
        b.Property(x => x.Value).HasPrecision(18, 2);
        b.HasOne<KitchenReturn>().WithMany().HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ReturnId, x.ItemId }).IsUnique();
    }
}

internal sealed class MealBatchConfiguration : IEntityTypeConfiguration<MealBatch>
{
    public void Configure(EntityTypeBuilder<MealBatch> b)
    {
        b.ToTable("MealBatches", t => t.HasCheckConstraint("CK_MealBatches_Qty", "\"ProducedQty\" > 0 AND \"RemainingQty\" >= 0 AND \"RemainingQty\" <= \"ProducedQty\""));
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProductionRun>().WithMany().HasForeignKey(x => x.ProductionRunId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProductionLine>().WithMany().HasForeignKey(x => x.ProductionLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ProductionRunId).IsUnique();
        b.HasIndex(x => x.ProductionLineId);
        b.HasIndex(x => new { x.MealId, x.UseByUtc });
        b.HasIndex(x => x.SponsorSupplierId);
    }
}

internal sealed class MealWasteConfiguration : IEntityTypeConfiguration<MealWaste>
{
    public void Configure(EntityTypeBuilder<MealWaste> b)
    {
        b.ToTable("MealWaste", t => t.HasCheckConstraint("CK_MealWaste_Qty", "\"Quantity\" > 0"));
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Reason).HasConversion<byte>();
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasOne<MealBatch>().WithMany().HasForeignKey(x => x.MealBatchId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.MealBatchId);
        b.HasIndex(x => x.ProductionLineId);
        b.HasIndex(x => x.SourceDistributionId);
    }
}

internal sealed class MealDistributionConfiguration : IEntityTypeConfiguration<MealDistribution>
{
    public void Configure(EntityTypeBuilder<MealDistribution> b)
    {
        b.ToTable("MealDistributions", t =>
        {
            t.HasCheckConstraint("CK_MealDistributions_Mode", "\"Mode\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_MealDistributions_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_MealDistributions_RecipientNote", "\"Mode\" <> 2 OR \"RecipientNote\" IS NOT NULL");
            t.HasCheckConstraint("CK_MealDistributions_Destination", "\"Mode\" <> 3 OR \"DestinationNameCopy\" IS NOT NULL");
        });
        b.ConfigureEntityConventions();
        KitchenV2Model.Header(b);
        b.Property(x => x.Mode).HasConversion<byte>();
        b.Property(x => x.Method).HasConversion<byte>();
        b.Property(x => x.Status).HasConversion<byte>();
        b.Property(x => x.DestinationNameCopy).HasMaxLength(200);
        b.Property(x => x.RecipientNote).HasMaxLength(500);
        b.Property(x => x.ReceiverName).HasMaxLength(150);
        b.Property(x => x.ProofFileName).HasMaxLength(255);
        b.Property(x => x.ShortfallReason).HasMaxLength(500);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.HasIndex(x => x.DestinationId);
    }
}

internal sealed class MealDistributionLineConfiguration : IEntityTypeConfiguration<MealDistributionLine>
{
    public void Configure(EntityTypeBuilder<MealDistributionLine> b)
    {
        b.ToTable("MealDistributionLines", t => t.HasCheckConstraint(
            "CK_MealDistributionLines_Qty", "\"RequestedQty\" > 0 AND \"DispatchedQty\" >= 0 AND (\"DeliveredQty\" IS NULL OR \"DeliveredQty\" BETWEEN 0 AND \"DispatchedQty\")"));
        b.ConfigureEntityConventions();
        b.HasOne<MealDistribution>().WithMany().HasForeignKey(x => x.DistributionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Meal>().WithMany().HasForeignKey(x => x.MealId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.DistributionId);
        b.HasIndex(x => x.FamilyId);
    }
}

internal sealed class MealDistributionAllocationConfiguration : IEntityTypeConfiguration<MealDistributionAllocation>
{
    public void Configure(EntityTypeBuilder<MealDistributionAllocation> b)
    {
        b.ToTable("MealDistributionAllocations", t => t.HasCheckConstraint("CK_MealDistributionAllocations_Qty", "\"Qty\" > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne<MealDistribution>().WithMany().HasForeignKey(x => x.DistributionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MealDistributionLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MealBatch>().WithMany().HasForeignKey(x => x.MealBatchId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.DistributionId);
        b.HasIndex(x => x.LineId);
        b.HasIndex(x => x.MealBatchId);
    }
}

internal sealed class DeletionLogConfiguration : IEntityTypeConfiguration<DeletionLog>
{
    public void Configure(EntityTypeBuilder<DeletionLog> b)
    {
        b.ToTable("DeletionLog");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Entity).HasMaxLength(60).IsRequired();
        b.Property(x => x.Number).HasMaxLength(30);
        b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.CancelledInvDocs).HasMaxLength(2000);
        b.HasIndex(x => x.KitchenId);
        b.HasIndex(x => x.AtUtc);
        b.HasIndex(x => new { x.Entity, x.EntityId });
    }
}
