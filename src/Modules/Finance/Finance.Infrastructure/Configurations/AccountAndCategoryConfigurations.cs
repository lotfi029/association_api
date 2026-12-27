using BuildingBlocks;
using Finance.Domain.Accounts;
using Finance.Domain.Categories;
using Finance.Domain.Funds;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class FinancialAccountConfiguration : IEntityTypeConfiguration<FinancialAccount>
{
    public void Configure(EntityTypeBuilder<FinancialAccount> builder)
    {
        builder.ToTable("FinancialAccounts", t =>
        {
            // D-FIN-10: no overdraft, ever. MoneyLedgerEngine's conditional UPDATE is the rule; this is the backstop.
            t.HasCheckConstraint("CK_FinancialAccounts_Balance", "\"Balance\" >= 0");
            t.HasCheckConstraint("CK_FinancialAccounts_OpeningBalance", "\"OpeningBalance\" >= 0");
            t.HasCheckConstraint("CK_FinancialAccounts_BankFields", "\"Type\" <> 2 OR (\"BankName\" IS NOT NULL AND \"AccountNumber\" IS NOT NULL)");
            t.HasCheckConstraint("CK_FinancialAccounts_Main", "NOT \"IsMain\" OR (\"Type\" = 1 AND \"IsActive\")");
        });
        builder.ConfigureEntityConventions();

        builder.Property(a => a.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => a.Number).IsUnique();
        builder.Property(a => a.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(a => a.Type).HasConversion<byte>();
        builder.Property(a => a.BankName).HasMaxLength(150);
        builder.Property(a => a.BankBranch).HasMaxLength(150);
        builder.Property(a => a.AccountNumber).HasMaxLength(50);
        builder.Property(a => a.Iban).HasMaxLength(34);
        builder.Property(a => a.Notes).HasMaxLength(500);
        builder.Property(a => a.OpeningBalance).HasPrecision(18, 2);

        // Written only by MoneyLedgerEngine's raw UPDATE: EF inserts the initial 0 and never writes it again.
        builder.Property(a => a.Balance).HasPrecision(18, 2);
        builder.Property(a => a.Balance).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        builder.HasOne<Fund>().WithMany().HasForeignKey(a => a.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.FundId);
        builder.HasIndex(a => a.FundId, "UX_FinancialAccounts_Main").IsUnique().HasFilter("\"IsMain\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class TransactionCategoryConfiguration : IEntityTypeConfiguration<TransactionCategory>
{
    public void Configure(EntityTypeBuilder<TransactionCategory> builder)
    {
        builder.ToTable("TransactionCategories", t =>
        {
            t.HasCheckConstraint("CK_TransactionCategories_AppliesTo", "\"AppliesTo\" BETWEEN 0 AND 3");
            t.HasCheckConstraint("CK_TransactionCategories_Kind", "\"Kind\" BETWEEN 0 AND 5");
        });
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Code).HasMaxLength(30).IsRequired();
        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(c => c.Direction).HasConversion<byte>();
        builder.Property(c => c.AppliesTo).HasConversion<byte>();
        builder.Property(c => c.Kind).HasConversion<byte>().HasDefaultValue(Finance.Domain.Enums.CategoryKind.Normal);

        // «تسوية فرق» exists twice, once per direction - so the name is unique per direction, not globally.
        builder.HasIndex(c => new { c.Direction, c.NameAr }).IsUnique();

        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
