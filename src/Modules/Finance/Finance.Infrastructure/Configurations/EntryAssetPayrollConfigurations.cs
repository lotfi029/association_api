using BuildingBlocks;
using Finance.Domain.Assets;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Payroll;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class SimpleEntryConfiguration : IEntityTypeConfiguration<SimpleEntry>
{
    public void Configure(EntityTypeBuilder<SimpleEntry> builder)
    {
        builder.ToTable("SimpleEntries", t =>
        {
            t.HasCheckConstraint("CK_SimpleEntries_Amount", "\"Amount\" > 0 AND \"Amount\" <= 100000000");
            t.HasCheckConstraint("CK_SimpleEntries_Open", "\"OpenAmount\" IS NULL OR \"OpenAmount\" BETWEEN 0 AND \"Amount\"");
            t.HasCheckConstraint("CK_SimpleEntries_Places", "\"FromPlace\" <> \"ToPlace\" OR \"FromCategoryId\" IS DISTINCT FROM \"ToCategoryId\"");
            t.HasCheckConstraint("CK_SimpleEntries_Category",
                "(\"FromPlace\" NOT IN (1, 2) OR \"FromCategoryId\" IS NOT NULL) AND (\"ToPlace\" NOT IN (1, 2) OR \"ToCategoryId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_SimpleEntries_Party",
                "(\"FromPlace\" NOT IN (3, 4) AND \"ToPlace\" NOT IN (3, 4)) OR \"PartySupplierId\" IS NOT NULL OR \"PartyText\" IS NOT NULL");
            t.HasCheckConstraint("CK_SimpleEntries_Template", "\"Template\" BETWEEN 1 AND 7");
            t.HasCheckConstraint("CK_SimpleEntries_PlaceRange", "\"FromPlace\" BETWEEN 1 AND 7 AND \"ToPlace\" BETWEEN 1 AND 7");
            t.HasCheckConstraint("CK_SimpleEntries_Status", "\"Status\" BETWEEN 1 AND 6");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(e => e.CarriesOpenAmount);

        builder.Property(e => e.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(e => e.Number).IsUnique();
        builder.Property(e => e.Template).HasConversion<byte>();
        builder.Property(e => e.FromPlace).HasConversion<byte>();
        builder.Property(e => e.ToPlace).HasConversion<byte>();
        builder.Property(e => e.Status).HasConversion<byte>();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.OpenAmount).HasPrecision(18, 2);
        builder.Property(e => e.PartyText).HasMaxLength(200);
        builder.Property(e => e.Description).HasMaxLength(500).IsRequired();
        builder.Property(e => e.Reason).HasMaxLength(500);
        builder.Property(e => e.Reference).HasMaxLength(100);
        builder.Property(e => e.AttachmentPath).HasMaxLength(500);
        builder.Property(e => e.AttachmentFileName).HasMaxLength(255);
        builder.Property(e => e.AttachmentContentType).HasMaxLength(100);
        builder.Property(e => e.RejectReason).HasMaxLength(500);

        builder.HasOne<Fund>().WithMany().HasForeignKey(e => e.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(e => e.FromCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(e => e.ToCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(e => e.RelatedTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimpleEntry>().WithMany().HasForeignKey(e => e.SourceEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimpleEntry>().WithMany().HasForeignKey(e => e.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimpleEntry>().WithMany().HasForeignKey(e => e.ReversedByEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Loan>().WithMany().HasForeignKey(e => e.LoanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PayrollPosting>().WithMany().HasForeignKey(e => e.PayrollPostingId).OnDelete(DeleteBehavior.Restrict);

        // A live mirror at most once per original: Rejected (4) / Cancelled (5) mirrors don't count.
        builder.HasIndex(e => e.ReversalOfId, "UX_SimpleEntries_ReversalOfId").IsUnique()
            .HasFilter("\"ReversalOfId\" IS NOT NULL AND \"Status\" NOT IN (4, 5)");
        builder.HasIndex(e => new { e.FundId, e.Status, e.Date });
        builder.HasIndex(e => e.PartySupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class AssetCategoryConfiguration : IEntityTypeConfiguration<AssetCategory>
{
    public void Configure(EntityTypeBuilder<AssetCategory> builder)
    {
        builder.ToTable("AssetCategories", t => t.HasCheckConstraint("CK_AssetCategories_Life", "\"DefaultLifeYears\" BETWEEN 0 AND 50"));
        builder.ConfigureEntityConventions();
        builder.Property(c => c.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(c => c.NameAr).IsUnique();
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class FixedAssetConfiguration : IEntityTypeConfiguration<FixedAsset>
{
    public void Configure(EntityTypeBuilder<FixedAsset> builder)
    {
        builder.ToTable("FixedAssets", t =>
        {
            t.HasCheckConstraint("CK_FixedAssets_Cost", "\"Cost\" > 0 AND \"Cost\" <= 100000000");
            t.HasCheckConstraint("CK_FixedAssets_OpeningDepreciation", "\"OpeningDepreciation\" >= 0 AND \"OpeningDepreciation\" <= \"Cost\"");
            t.HasCheckConstraint("CK_FixedAssets_Life", "\"LifeYears\" BETWEEN 0 AND 50");
            t.HasCheckConstraint("CK_FixedAssets_Source", "\"Source\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_FixedAssets_Status", "\"Status\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_FixedAssets_DisposalType", "\"DisposalType\" IS NULL OR \"DisposalType\" BETWEEN 1 AND 4");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(a => a.Monthly);
        builder.Ignore(a => a.Depreciable);

        builder.Property(a => a.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => a.Number).IsUnique();
        builder.Property(a => a.NameAr).HasMaxLength(200).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(a => a.Source).HasConversion<byte>();
        builder.Property(a => a.Status).HasConversion<byte>();
        builder.Property(a => a.DisposalType).HasConversion<byte?>();
        builder.Property(a => a.Cost).HasPrecision(18, 2);
        builder.Property(a => a.OpeningDepreciation).HasPrecision(18, 2);
        builder.Property(a => a.Location).HasMaxLength(200);
        builder.Property(a => a.Notes).HasMaxLength(1000);
        builder.Property(a => a.DisposalReason).HasMaxLength(500);

        builder.HasOne<AssetCategory>().WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(a => a.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.PurchaseTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.SaleTransactionId).OnDelete(DeleteBehavior.Restrict);

        // One live asset per purchase; a removed asset (R5, IsActive false) frees the link.
        builder.HasIndex(a => a.PurchaseTransactionId, "UX_FixedAssets_PurchaseTransactionId").IsUnique()
            .HasFilter("\"PurchaseTransactionId\" IS NOT NULL AND \"IsActive\"");
        builder.HasIndex(a => a.CustodianEmployeeId);
        builder.HasIndex(a => new { a.FundId, a.Status });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>Written by the monthly run, deleted only by "undo the latest run" - no <c>xmin</c>.</summary>
internal sealed class AssetDepreciationConfiguration : IEntityTypeConfiguration<AssetDepreciation>
{
    public void Configure(EntityTypeBuilder<AssetDepreciation> builder)
    {
        builder.ToTable("AssetDepreciation", t =>
        {
            t.HasCheckConstraint("CK_AssetDepreciation_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_AssetDepreciation_Month", "\"Month\" BETWEEN 1 AND 12");
        });
        builder.HasKey(d => new { d.AssetId, d.Year, d.Month });
        builder.Property(d => d.Amount).HasPrecision(18, 2);
        builder.Property(d => d.AccumulatedAfter).HasPrecision(18, 2);
        builder.HasOne<FixedAsset>().WithMany().HasForeignKey(d => d.AssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.Year, d.Month });
        builder.HasIndex(d => d.RunId);
    }
}

internal sealed class PayrollPostingConfiguration : IEntityTypeConfiguration<PayrollPosting>
{
    public void Configure(EntityTypeBuilder<PayrollPosting> builder)
    {
        builder.ToTable("PayrollPostings", t =>
        {
            t.HasCheckConstraint("CK_PayrollPostings_Month", "\"Month\" BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_PayrollPostings_Status", "\"Status\" BETWEEN 1 AND 3");
        });
        builder.ConfigureEntityConventions();
        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique();
        builder.Property(p => p.Status).HasConversion<byte>();
        foreach (string money in new[] { "Gross", "Insurance", "Tax", "Other", "EmployerShare", "Net" })
        {
            builder.Property<decimal>(money).HasPrecision(18, 2);
        }

        builder.Property(p => p.ReverseReason).HasMaxLength(500);

        // SR-8.4: one live posting per month - a reversed one (3) frees the month.
        builder.HasIndex(p => new { p.Year, p.Month }, "UX_PayrollPostings_Month_Live").IsUnique().HasFilter("\"Status\" <> 3");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class PayrollPostingLineConfiguration : IEntityTypeConfiguration<PayrollPostingLine>
{
    public void Configure(EntityTypeBuilder<PayrollPostingLine> builder)
    {
        builder.ToTable("PayrollPostingLines", t =>
        {
            t.HasCheckConstraint("CK_PayrollPostingLines_Net", "\"Net\" = \"Gross\" - \"Insurance\" - \"Tax\" - \"Other\" AND \"Net\" >= 0");
            t.HasCheckConstraint("CK_PayrollPostingLines_Amounts",
                "\"Gross\" >= 0 AND \"Insurance\" >= 0 AND \"Tax\" >= 0 AND \"Other\" >= 0 AND \"EmployerShare\" >= 0 AND \"Headcount\" >= 0");
        });
        builder.ConfigureEntityConventions();
        builder.Property(l => l.DepartmentName).HasMaxLength(150).IsRequired();
        foreach (string money in new[] { "Gross", "Insurance", "Tax", "Other", "EmployerShare", "Net" })
        {
            builder.Property<decimal>(money).HasPrecision(18, 2);
        }

        builder.HasOne<PayrollPosting>().WithMany().HasForeignKey(l => l.PostingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(l => l.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.Restrict);

        // DepartmentId is a bare Guid into hr - no foreign key across schemas.
        builder.HasIndex(l => new { l.PostingId, l.DepartmentId }).IsUnique();

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
