using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>FAM-A1 (plan §2.2). Every index is named in its <c>HasIndex</c> call (the N1 lesson - two unnamed indexes on the
/// same column merge into one):
/// <list type="bullet">
/// <item><c>UX_FamilyMembers_NationalId</c> - unique across EVERY member of every family, whatever their status (O3);</item>
/// <item><c>UX_FamilyMembers_ActiveHead</c> - at most one active head per family (rule 2; "at least one" is the handlers'
/// and the migration's job);</item>
/// <item><c>IX_FamilyMembers_FamilyId</c> - the list's per-family subqueries (FAM-A0 R8).</item>
/// </list>
/// FAM-A5 (F6): <b><c>Status</c> (Active / Deceased / Left) is the member's state.</b> The <c>IsActive</c> column comes only
/// from the shared <c>ConfigureEntityConventions</c> convention: every member is
/// created with it true and nothing ever changes it - never read it (or filter on it) for a member; read <c>Status</c>.
/// It is kept, not dropped, because the convention is shared by every entity (proof fam A1.1 asserts no member has it
/// false).</summary>
internal sealed class FamilyMemberConfiguration : IEntityTypeConfiguration<FamilyMember>
{
    public void Configure(EntityTypeBuilder<FamilyMember> builder)
    {
        builder.ToTable("FamilyMembers", t =>
        {
            t.HasCheckConstraint("CK_FamilyMembers_Relation", "\"Relation\" BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_FamilyMembers_RelationOther", "\"Relation\" <> 12 OR \"RelationOther\" IS NOT NULL");
            t.HasCheckConstraint("CK_FamilyMembers_Head", "NOT \"IsHead\" OR \"Relation\" = 1");
            t.HasCheckConstraint("CK_FamilyMembers_Gender", "\"Gender\" IS NULL OR \"Gender\" IN (1, 2)");
            t.HasCheckConstraint("CK_FamilyMembers_Status", "\"Status\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_FamilyMembers_HeadActive", "NOT \"IsHead\" OR \"Status\" = 1");
        });
        builder.ConfigureEntityConventions();

        builder.Property(m => m.MemberNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(m => m.MemberNumber, "UX_FamilyMembers_Number").IsUnique();

        builder.Property(m => m.FullNameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(m => m.Relation).HasConversion<byte>();
        builder.Property(m => m.RelationOther).HasMaxLength(60);
        builder.Property(m => m.Gender).HasConversion<byte?>();
        builder.Property(m => m.NationalId).HasMaxLength(30);
        builder.Property(m => m.Phone).HasMaxLength(30);
        builder.Property(m => m.EducationDetail).HasMaxLength(100);
        builder.Property(m => m.Occupation).HasMaxLength(100);
        builder.Property(m => m.HealthNotes).HasMaxLength(500);
        builder.Property(m => m.Status).HasConversion<byte>();
        builder.Property(m => m.StatusReason).HasMaxLength(500);
        builder.Property(m => m.Notes).HasMaxLength(1000);
        builder.Ignore(m => m.RelationAr);

        builder.HasIndex(m => m.NationalId, "UX_FamilyMembers_NationalId").IsUnique().HasFilter("\"NationalId\" IS NOT NULL");
        builder.HasIndex(m => m.FamilyId, "UX_FamilyMembers_ActiveHead").IsUnique().HasFilter("\"IsHead\" AND \"Status\" = 1");
        builder.HasIndex(m => m.FamilyId, "IX_FamilyMembers_FamilyId");

        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(m => m.FamilyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EducationStatus>().WithMany().HasForeignKey(m => m.EducationStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkStatus>().WithMany().HasForeignKey(m => m.WorkStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<HealthStatus>().WithMany().HasForeignKey(m => m.HealthStatusId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>FAM-A1 (plan §2.4): insert-only (the migration's triggers), so no <c>xmin</c>.</summary>
internal sealed class FamilyEventConfiguration : IEntityTypeConfiguration<FamilyEvent>
{
    public void Configure(EntityTypeBuilder<FamilyEvent> builder)
    {
        builder.ToTable("FamilyEvents", t =>
        {
            t.HasCheckConstraint("CK_FamilyEvents_Kind", "\"Kind\" BETWEEN 1 AND 7");
            t.HasCheckConstraint("CK_FamilyEvents_ReasonKind", "\"ReasonKind\" BETWEEN 1 AND 7");
            t.HasCheckConstraint("CK_FamilyEvents_ReasonText", "char_length(\"ReasonText\") BETWEEN 3 AND 500");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<byte>();
        builder.Property(e => e.ReasonKind).HasConversion<byte>();
        builder.Property(e => e.ReasonText).HasMaxLength(FamilyEvent.ReasonTextMax).IsRequired();
        builder.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(e => new { e.FamilyId, e.AtUtc }, "IX_FamilyEvents_FamilyId_AtUtc");
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(e => e.FamilyId).OnDelete(DeleteBehavior.Restrict);
    }
}
