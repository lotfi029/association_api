using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

// FC A2 (schema v5 §2-§5): the case-study tables. Every lookup: NameAr (ar_eg_icu), SortOrder, IsActive; deactivated, never
// deleted.

internal static class CaseLookupMapping
{
    public static void MapLookup<T>(this EntityTypeBuilder<T> builder, string table)
        where T : CaseLookup
    {
        builder.ToTable(table);
        builder.ConfigureEntityConventions();
        builder.Property(l => l.NameAr).HasMaxLength(CaseLookup.NameMax).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(l => l.SortOrder).HasDefaultValue(0);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class GovernorateConfiguration : IEntityTypeConfiguration<Governorate>
{
    public void Configure(EntityTypeBuilder<Governorate> builder)
    {
        builder.MapLookup("Governorates");
        builder.Property(g => g.Code).HasMaxLength(2);
        builder.HasIndex(g => g.NameAr, "UX_Governorates_Name").IsUnique();
    }
}

internal sealed class CenterConfiguration : IEntityTypeConfiguration<Center>
{
    public void Configure(EntityTypeBuilder<Center> builder)
    {
        builder.MapLookup("Centers");
        builder.HasOne<Governorate>().WithMany().HasForeignKey(c => c.GovernorateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.GovernorateId, c.NameAr }, "UX_Centers_Name").IsUnique();
    }
}

internal sealed class VillageConfiguration : IEntityTypeConfiguration<Village>
{
    public void Configure(EntityTypeBuilder<Village> builder)
    {
        builder.MapLookup("Villages");
        builder.HasOne<Center>().WithMany().HasForeignKey(v => v.CenterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.CenterId, v.NameAr }, "UX_Villages_Name").IsUnique();
    }
}

internal sealed class IncomeTypeConfiguration : IEntityTypeConfiguration<IncomeType>
{
    public void Configure(EntityTypeBuilder<IncomeType> builder)
    {
        builder.MapLookup("IncomeTypes");
        builder.HasIndex(t => t.NameAr, "UX_IncomeTypes_Name").IsUnique();
    }
}

internal sealed class ExpenseTypeConfiguration : IEntityTypeConfiguration<ExpenseType>
{
    public void Configure(EntityTypeBuilder<ExpenseType> builder)
    {
        builder.MapLookup("ExpenseTypes");
        builder.HasIndex(t => t.NameAr, "UX_ExpenseTypes_Name").IsUnique();
        builder.HasOne<NeedCategory>().WithMany().HasForeignKey(t => t.NeedCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.NeedCategoryId, "IX_ExpenseTypes_NeedCategoryId");
    }
}

internal sealed class DocumentTypeConfiguration : IEntityTypeConfiguration<DocumentType>
{
    public void Configure(EntityTypeBuilder<DocumentType> builder)
    {
        builder.MapLookup("DocumentTypes");
        builder.HasIndex(t => t.NameAr, "UX_DocumentTypes_Name").IsUnique();
    }
}

internal sealed class FamilyIncomeConfiguration : IEntityTypeConfiguration<FamilyIncome>
{
    public void Configure(EntityTypeBuilder<FamilyIncome> builder)
    {
        builder.ToTable("FamilyIncomes", t => t.HasCheckConstraint("CK_FamilyIncomes_Amount", "\"Amount\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(l => l.Amount).HasPrecision(12, 2);
        builder.Property(l => l.Note).HasMaxLength(FamilyMoneyLine.NoteMax);
        builder.HasOne<Family>().WithMany().HasForeignKey(l => l.FamilyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(l => l.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<IncomeType>().WithMany().HasForeignKey(l => l.IncomeTypeId).OnDelete(DeleteBehavior.Restrict);
        // NWF (D26): income has no need link; one line per (family, person, type).
        builder.HasIndex(l => new { l.FamilyId, l.BeneficiaryId, l.IncomeTypeId }, "UX_FamilyIncomes_Line").IsUnique().AreNullsDistinct(false);
        builder.HasIndex(l => l.BeneficiaryId, "IX_FamilyIncomes_BeneficiaryId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class FamilyExpenseConfiguration : IEntityTypeConfiguration<FamilyExpense>
{
    public void Configure(EntityTypeBuilder<FamilyExpense> builder)
    {
        builder.ToTable("FamilyExpenses", t =>
        {
            t.HasCheckConstraint("CK_FamilyExpenses_Amount", "\"Amount\" >= 0");
            t.HasCheckConstraint("CK_FamilyExpenses_Status", "\"Status\" IN (1, 2)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(l => l.Amount).HasPrecision(12, 2);
        builder.Property(l => l.Note).HasMaxLength(FamilyMoneyLine.NoteMax);
        builder.HasOne<Family>().WithMany().HasForeignKey(l => l.FamilyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(l => l.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ExpenseType>().WithMany().HasForeignKey(l => l.ExpenseTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Status).HasConversion<short>().HasDefaultValue(FamilyExpenseStatus.Open).HasSentinel((FamilyExpenseStatus)0);
        // NWF (D29): no uniqueness - any number of lines, even of the same person and type.
        builder.HasIndex(l => l.FamilyId, "IX_FamilyExpenses_Family");
        builder.HasIndex(l => l.BeneficiaryId, "IX_FamilyExpenses_BeneficiaryId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class FamilyHousingConfiguration : IEntityTypeConfiguration<FamilyHousing>
{
    public void Configure(EntityTypeBuilder<FamilyHousing> builder)
    {
        builder.ToTable("FamilyHousing", t =>
        {
            t.HasCheckConstraint("CK_FamilyHousing_Floors", "\"FloorsCount\" BETWEEN 0 AND 50");
            t.HasCheckConstraint("CK_FamilyHousing_Rooms", "\"RoomsCount\" BETWEEN 0 AND 50");
            t.HasCheckConstraint("CK_FamilyHousing_Enums", "(\"DwellingType\" IS NULL OR \"DwellingType\" BETWEEN 1 AND 3) AND (\"Tenure\" IS NULL OR \"Tenure\" BETWEEN 1 AND 5) AND (\"Bathroom\" IS NULL OR \"Bathroom\" BETWEEN 1 AND 3) AND (\"Roof\" IS NULL OR \"Roof\" BETWEEN 1 AND 4) AND (\"Walls\" IS NULL OR \"Walls\" BETWEEN 1 AND 3) AND (\"Flooring\" IS NULL OR \"Flooring\" BETWEEN 1 AND 4) AND (\"Paint\" IS NULL OR \"Paint\" BETWEEN 1 AND 3) AND (\"OverallCondition\" IS NULL OR \"OverallCondition\" BETWEEN 1 AND 4)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(h => h.Id).HasColumnName("FamilyId");
        builder.HasOne<Family>().WithOne().HasForeignKey<FamilyHousing>(h => h.Id).OnDelete(DeleteBehavior.Cascade);
        foreach (string p in new[] { "DwellingType", "Tenure", "Bathroom", "Roof", "Walls", "Flooring", "Paint", "OverallCondition" })
        {
            builder.Property(p).HasConversion<short>();
        }

        builder.Property(h => h.Notes).HasMaxLength(FamilyHousing.NotesMax);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class FamilyResearchConfiguration : IEntityTypeConfiguration<FamilyResearch>
{
    public void Configure(EntityTypeBuilder<FamilyResearch> builder)
    {
        builder.ToTable("FamilyResearch", t => t.HasCheckConstraint("CK_FamilyResearch_Opinion", "\"ResearcherOpinion\" IS NULL OR \"ResearcherOpinion\" BETWEEN 1 AND 3"));
        builder.ConfigureEntityConventions();
        builder.Property(r => r.Id).HasColumnName("FamilyId");
        builder.HasOne<Family>().WithOne().HasForeignKey<FamilyResearch>(r => r.Id).OnDelete(DeleteBehavior.Cascade);
        builder.Property(r => r.ResearcherOpinion).HasConversion<short>();
        builder.Property(r => r.ResearcherName).HasMaxLength(FamilyResearch.NameMax).UseCollation("ar_eg_icu");
        builder.Property(r => r.ReviewerName).HasMaxLength(FamilyResearch.NameMax).UseCollation("ar_eg_icu");
        builder.Property(r => r.ResearcherNotes).HasMaxLength(FamilyResearch.NotesMax);
        builder.Property(r => r.ReviewerNotes).HasMaxLength(FamilyResearch.NotesMax);
        builder.HasIndex(r => r.ResearcherOpinion, "IX_FamilyResearch_Opinion");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class NeedCategoryConfiguration : IEntityTypeConfiguration<NeedCategory>
{
    public void Configure(EntityTypeBuilder<NeedCategory> builder)
    {
        builder.ToTable("NeedCategories", t =>
        {
            t.HasCheckConstraint("CK_NeedCategories_Level", "\"Level\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_NeedCategories_Target", "\"Target\" IS NULL OR \"Target\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_NeedCategories_MinAge", "\"MinAge\" IS NULL OR \"MinAge\" BETWEEN 0 AND 120");
            t.HasCheckConstraint("CK_NeedCategories_Cost", "\"DefaultUnitCost\" IS NULL OR \"DefaultUnitCost\" >= 0");
            t.HasCheckConstraint(
                "CK_NeedCategories_RootRules",
                "(\"Level\" = 1 AND \"Target\" IS NOT NULL) OR (\"Level\" > 1 AND \"Target\" IS NULL AND NOT \"IsSensitive\" AND \"MinAge\" IS NULL AND \"SocialStatusFilter\" IS NULL)");
            t.HasCheckConstraint("CK_NeedCategories_Parent", "(\"Level\" = 1) = (\"ParentId\" IS NULL)");
            t.HasCheckConstraint("CK_NeedCategories_Sponsorable", "\"Level\" = 1 OR NOT \"IsSponsorable\""); // SPM
        });
        builder.ConfigureEntityConventions();
        builder.Property(c => c.NameAr).HasMaxLength(NeedCategory.NameMax).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(c => c.Target).HasConversion<short>();
        builder.Property(c => c.SocialStatusFilter).HasColumnType("jsonb");
        builder.Property(c => c.DefaultUnit).HasMaxLength(NeedCategory.UnitMax).UseCollation("ar_eg_icu");
        builder.Property(c => c.DefaultUnitCost).HasPrecision(12, 2);
        builder.HasOne<NeedCategory>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ParentId, c.NameAr }, "UX_NeedCategories_Sibling").IsUnique().AreNullsDistinct(false);
        builder.HasIndex(c => c.ParentId, "IX_NeedCategories_ParentId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>NWF (03-schema.md <c>ben.Needs</c>): one need = one item with a kind. The shape checks mirror
/// <see cref="NeedShape"/>; readiness («بيانات ناقصة») is the app's, so the database accepts an incomplete need.</summary>
internal sealed class NeedConfiguration : IEntityTypeConfiguration<Need>
{
    public void Configure(EntityTypeBuilder<Need> builder)
    {
        builder.ToTable("Needs", t =>
        {
            t.HasCheckConstraint("CK_Needs_Kind", "\"Kind\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_Needs_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Needs_Priority", "\"Priority\" IN (1, 2)");
            t.HasCheckConstraint("CK_Needs_PeriodType", "\"PeriodType\" IS NULL OR \"PeriodType\" IN (1, 2)");
            t.HasCheckConstraint("CK_Needs_Quantity", "\"Quantity\" IS NULL OR \"Quantity\" > 0");
            t.HasCheckConstraint("CK_Needs_Amount", "\"Amount\" IS NULL OR \"Amount\" > 0");
            t.HasCheckConstraint(
                "CK_Needs_Kind_Shape",
                "(\"Kind\" IN (1, 2) AND \"ItemId\" IS NOT NULL AND \"Quantity\" IS NOT NULL AND \"Amount\" IS NULL AND \"AccountId\" IS NULL"
                + " AND \"FundId\" IS NULL AND \"ExpenseCategoryId\" IS NULL)"
                + " OR (\"Kind\" = 3 AND \"Amount\" IS NOT NULL AND \"ItemId\" IS NULL AND \"Quantity\" IS NULL AND \"WarehouseId\" IS NULL"
                + " AND \"ReceiverName\" IS NULL AND \"ReceiverNationalId\" IS NULL AND \"ReceiverPhone\" IS NULL AND \"PeriodType\" IS NULL)");
            t.HasCheckConstraint("CK_Needs_Kind_Status", "(\"Status\" <> 5 OR \"Kind\" = 2) AND (\"Status\" <> 4 OR \"Kind\" IN (1, 3))");
            t.HasCheckConstraint("CK_Needs_Completed", "(\"Status\" IN (2, 4, 5)) = (\"CompletedByDocId\" IS NOT NULL)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(n => n.Number).HasMaxLength(Need.NumberMax).IsRequired();
        builder.Property(n => n.Kind).HasConversion<short>();
        builder.Property(n => n.Status).HasConversion<short>().HasDefaultValue(NeedStatus.Draft).HasSentinel((NeedStatus)0);
        builder.Property(n => n.Priority).HasConversion<short>().HasDefaultValue(NeedPriority.Normal).HasSentinel((NeedPriority)0);
        builder.Property(n => n.PeriodType).HasConversion<short?>();
        builder.Property(n => n.Quantity).HasPrecision(18, 3);
        builder.Property(n => n.Amount).HasPrecision(12, 2);
        builder.Property(n => n.ReceiverName).HasMaxLength(Need.ReceiverNameMax).UseCollation("ar_eg_icu");
        builder.Property(n => n.ReceiverNationalId).HasMaxLength(Need.ReceiverNationalIdMax);
        builder.Property(n => n.ReceiverPhone).HasMaxLength(Need.ReceiverPhoneMax);
        builder.Property(n => n.Description).HasMaxLength(Need.DescriptionMax).UseCollation("ar_eg_icu");
        builder.Property(n => n.StatusReason).HasMaxLength(Need.StatusReasonMax);
        builder.Property(n => n.CompletedByDocType).HasMaxLength(Need.DocTypeMax);
        builder.Property(n => n.CompletedByDocNumber).HasMaxLength(Need.DocNumberMax);
        builder.Property(n => n.Notes).HasMaxLength(Need.NotesMax);
        builder.HasOne<Family>().WithMany().HasForeignKey(n => n.FamilyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(n => n.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<NeedCategory>().WithMany().HasForeignKey(n => n.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(n => n.Number, "UX_Needs_Number").IsUnique();
        builder.HasIndex(n => new { n.FamilyId, n.Status }, "IX_Needs_Family_Status");
        builder.HasIndex(n => new { n.Status, n.Priority, n.CreatedAtUtc, n.Id }, "IX_Needs_Board"); // the dashboard order
        builder.HasIndex(n => n.ItemId, "IX_Needs_Item_Open").HasFilter("\"Status\" = 1"); // waitingOnItem
        builder.HasIndex(n => n.BeneficiaryId, "IX_Needs_BeneficiaryId");
        builder.HasIndex(n => n.CategoryId, "IX_Needs_CategoryId");
        // D27: the expense line a need came from; a deleted line only drops the reference.
        builder.HasOne<FamilyExpense>().WithMany().HasForeignKey(n => n.SourceExpenseLineId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(n => n.SourceExpenseLineId, "UX_Needs_SourceExpense_Open")
            .IsUnique().HasFilter("\"Status\" = 1 AND \"SourceExpenseLineId\" IS NOT NULL"); // D27: one Draft need per line
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class NeedDocumentConfiguration : IEntityTypeConfiguration<NeedDocument>
{
    public void Configure(EntityTypeBuilder<NeedDocument> builder)
    {
        builder.ToTable("NeedDocuments");
        builder.ConfigureEntityConventions();
        builder.Property(d => d.Note).HasMaxLength(NeedDocument.NoteMax);
        builder.HasOne<Need>().WithMany().HasForeignKey(d => d.NeedId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Attachment>().WithMany().HasForeignKey(d => d.AttachmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DocumentType>().WithMany().HasForeignKey(d => d.DocumentTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.NeedId, d.AttachmentId }, "UX_NeedDocuments_Need_Attachment").IsUnique();
        builder.HasIndex(d => d.AttachmentId, "IX_NeedDocuments_AttachmentId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>NWF: <c>ben.LegacySensitiveIds</c> - filled once by the NWF migration, read by the health filters.</summary>
internal sealed class LegacySensitiveIdConfiguration : IEntityTypeConfiguration<LegacySensitiveId>
{
    public void Configure(EntityTypeBuilder<LegacySensitiveId> builder)
    {
        builder.ToTable("LegacySensitiveIds");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
    }
}
