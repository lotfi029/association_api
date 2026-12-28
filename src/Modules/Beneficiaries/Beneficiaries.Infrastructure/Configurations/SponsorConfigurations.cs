using Beneficiaries.Domain.Sponsorships;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>SPN: the sponsorship engine's tables, schema <c>spn</c>. No foreign key leaves the schema (families, persons, need
/// lines, items, warehouses, suppliers and funds are ids checked through the contracts).</summary>
internal static class Spn
{
    public const string Schema = "spn";
}

internal sealed class DurationTypeConfiguration : IEntityTypeConfiguration<DurationType>
{
    public void Configure(EntityTypeBuilder<DurationType> builder)
    {
        builder.ToTable("DurationTypes", Spn.Schema, t => t.HasCheckConstraint("CK_DurationTypes_Range", "\"Unit\" BETWEEN 1 AND 4 AND \"Every\" BETWEEN 1 AND 366"));
        builder.ConfigureEntityConventions();
        builder.Property(d => d.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(d => d.NameAr).IsUnique().HasDatabaseName("UX_DurationTypes_NameAr");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorEngineSettingsConfiguration : IEntityTypeConfiguration<SponsorEngineSettings>
{
    public void Configure(EntityTypeBuilder<SponsorEngineSettings> builder)
    {
        builder.ToTable("Settings", Spn.Schema);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.ApprovalLimit).HasPrecision(18, 2);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorNeedConfiguration : IEntityTypeConfiguration<SponsorNeed>
{
    public void Configure(EntityTypeBuilder<SponsorNeed> builder)
    {
        builder.ToTable("Needs", Spn.Schema, t =>
        {
            t.HasCheckConstraint("CK_Needs_Enums", "\"Kind\" IN (1, 2) AND \"Nature\" IN (1, 2) AND \"PriceSource\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 6");
            t.HasCheckConstraint("CK_Needs_Goods", "\"Nature\" = 1 OR (\"ItemId\" IS NOT NULL AND \"WarehouseId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Needs_Repeating", "\"Kind\" = 1 OR \"DurationTypeId\" IS NOT NULL");
            t.HasCheckConstraint("CK_Needs_Recipient", "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");
            t.HasCheckConstraint("CK_Needs_SponsorNoPerson", "\"RecipientSupplierId\" IS NULL OR (\"BeneficiaryId\" IS NULL AND \"NeedLineId\" IS NULL)");
        });
        builder.ConfigureEntityConventions();
        // EF Core 10 named this key "PK_Needs1" because ben."Needs" already used "PK_Needs" in the same
        // model. EF Core 11 scopes key names per schema and would rename it to "PK_Needs". Pinned to
        // the name the live database already has, so the .NET 11 upgrade needs no migration.
        builder.HasKey(n => n.Id).HasName("PK_Needs1");
        builder.Property(n => n.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(n => n.Number).IsUnique().HasDatabaseName("UX_SpnNeeds_Number");
        builder.Property(n => n.TitleAr).HasMaxLength(200).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(n => n.Notes).HasMaxLength(1000);
        builder.Property(n => n.EndReason).HasMaxLength(500);
        builder.HasIndex(n => n.FamilyId).HasDatabaseName("IX_SpnNeeds_FamilyId");
        builder.HasIndex(n => n.RecipientSupplierId).HasDatabaseName("IX_SpnNeeds_RecipientSupplierId");
        builder.HasIndex(n => n.Status).HasDatabaseName("IX_SpnNeeds_Status");
        builder.HasOne<DurationType>().WithMany().HasForeignKey(n => n.DurationTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class NeedCostConfiguration : IEntityTypeConfiguration<NeedCost>
{
    public void Configure(EntityTypeBuilder<NeedCost> builder)
    {
        builder.ToTable("NeedCosts", Spn.Schema, t => t.HasCheckConstraint("CK_NeedCosts_Amount", "\"Amount\" > 0 AND \"Kind\" IN (1, 2) AND \"Status\" IN (1, 2, 3)"));
        builder.ConfigureEntityConventions();
        builder.Property(c => c.Quantity).HasPrecision(18, 3);
        builder.Property(c => c.UnitPrice).HasPrecision(18, 6);
        builder.Property(c => c.Amount).HasPrecision(18, 2);
        builder.Property(c => c.Reason).HasMaxLength(500);
        builder.Property(c => c.DecisionNote).HasMaxLength(500);
        builder.HasIndex(c => new { c.NeedId, c.Kind, c.EffectiveFrom }).HasDatabaseName("IX_NeedCosts_Need");

        // One waiting change per need and kind.
        builder.HasIndex(c => new { c.NeedId, c.Kind }).IsUnique().HasFilter("\"Status\" = 1").HasDatabaseName("UX_NeedCosts_Proposed");
        builder.HasOne<SponsorNeed>().WithMany().HasForeignKey(c => c.NeedId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorshipConfiguration : IEntityTypeConfiguration<Sponsorship>
{
    public void Configure(EntityTypeBuilder<Sponsorship> builder)
    {
        builder.ToTable("Sponsorships", Spn.Schema, t => t.HasCheckConstraint("CK_Sponsorships_Enums", "\"Type\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 4"));
        builder.ConfigureEntityConventions();
        builder.Property(s => s.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(s => s.Number).IsUnique().HasDatabaseName("UX_Sponsorships_Number");
        builder.Property(s => s.NameAr).HasMaxLength(200).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(s => s.Notes).HasMaxLength(1000);
        builder.Property(s => s.CloseReason).HasMaxLength(500);
        builder.HasIndex(s => s.FundId).IsUnique().HasDatabaseName("UX_Sponsorships_FundId");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorshipMemberConfiguration : IEntityTypeConfiguration<SponsorshipMember>
{
    public void Configure(EntityTypeBuilder<SponsorshipMember> builder)
    {
        builder.ToTable("SponsorshipMembers", Spn.Schema, t => t.HasCheckConstraint("CK_SponsorshipMembers_Enums", "\"Share\" IN (1, 2, 3) AND \"PaysIn\" IN (1, 2) AND \"Status\" IN (1, 2)"));
        builder.ConfigureEntityConventions();
        builder.Property(m => m.Notes).HasMaxLength(500);
        builder.Property(m => m.EndReason).HasMaxLength(500);
        builder.HasIndex(m => new { m.SponsorshipId, m.SupplierId }).IsUnique().HasFilter("\"Status\" = 1").HasDatabaseName("UX_SponsorshipMembers_Live");
        builder.HasIndex(m => m.SupplierId).HasDatabaseName("IX_SponsorshipMembers_SupplierId");
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(m => m.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DurationType>().WithMany().HasForeignKey(m => m.DurationTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MemberAmountConfiguration : IEntityTypeConfiguration<MemberAmount>
{
    public void Configure(EntityTypeBuilder<MemberAmount> builder)
    {
        builder.ToTable("MemberAmounts", Spn.Schema, t => t.HasCheckConstraint("CK_MemberAmounts_Amount", "\"Amount\" > 0"));
        builder.ConfigureEntityConventions();
        builder.Property(a => a.Amount).HasPrecision(18, 2);
        builder.Property(a => a.Reason).HasMaxLength(500);
        builder.HasIndex(a => new { a.MemberId, a.EffectiveFrom }).IsUnique().HasDatabaseName("UX_MemberAmounts_From");
        builder.HasOne<SponsorshipMember>().WithMany().HasForeignKey(a => a.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class NeedAssignmentConfiguration : IEntityTypeConfiguration<NeedAssignment>
{
    public void Configure(EntityTypeBuilder<NeedAssignment> builder)
    {
        builder.ToTable("Assignments", Spn.Schema, t =>
        {
            t.HasCheckConstraint("CK_Assignments_Enums", "\"Source\" IN (1, 2) AND \"Status\" IN (1, 2)");
            t.HasCheckConstraint("CK_Assignments_Recipient", "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(a => a.EndReason).HasMaxLength(500);

        // A need is assigned to one sponsorship at a time.
        builder.HasIndex(a => a.NeedId).IsUnique().HasFilter("\"Status\" = 1").HasDatabaseName("UX_Assignments_Need_Live");
        builder.HasIndex(a => a.SponsorshipId).HasDatabaseName("IX_Assignments_SponsorshipId");
        builder.HasIndex(a => a.FamilyId).HasDatabaseName("IX_Assignments_FamilyId");
        builder.HasIndex(a => a.RecipientSupplierId).HasDatabaseName("IX_Assignments_RecipientSupplierId");
        builder.HasOne<SponsorNeed>().WithMany().HasForeignKey(a => a.NeedId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(a => a.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SponsorshipMember>().WithMany().HasForeignKey(a => a.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorPaymentConfiguration : IEntityTypeConfiguration<SponsorPayment>
{
    public void Configure(EntityTypeBuilder<SponsorPayment> builder)
    {
        builder.ToTable("Payments", Spn.Schema, t => t.HasCheckConstraint("CK_Payments_Amount", "\"Amount\" > 0 AND \"Status\" BETWEEN 1 AND 4"));
        builder.ConfigureEntityConventions();
        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique().HasDatabaseName("UX_Payments_Number");
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Reference).HasMaxLength(100);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.DecisionNote).HasMaxLength(500);
        builder.HasIndex(p => new { p.SponsorshipId, p.MemberId }).HasDatabaseName("IX_Payments_Member");
        builder.HasIndex(p => new { p.FundId, p.Status }).HasDatabaseName("IX_Payments_Fund");
        builder.HasIndex(p => p.SupplierId).HasDatabaseName("IX_Payments_SupplierId");
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(p => p.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SponsorshipMember>().WithMany().HasForeignKey(p => p.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class DisbursementOrderConfiguration : IEntityTypeConfiguration<DisbursementOrder>
{
    public void Configure(EntityTypeBuilder<DisbursementOrder> builder)
    {
        builder.ToTable("Orders", Spn.Schema, t =>
        {
            t.HasCheckConstraint("CK_Orders_Enums", "\"Kind\" IN (1, 2) AND \"Status\" BETWEEN 1 AND 5 AND \"Total\" >= 0");
            t.HasCheckConstraint("CK_Orders_ChargeChoice", "\"ChargeChoice\" IN (1, 2)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(o => o.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(o => o.Number).IsUnique().HasDatabaseName("UX_Orders_Number");
        builder.Property(o => o.Total).HasPrecision(18, 2);
        builder.Property(o => o.FundBalanceAtExecution).HasPrecision(18, 2);
        builder.Property(o => o.Notes).HasMaxLength(500);
        builder.Property(o => o.CancelReason).HasMaxLength(500);
        builder.Property(o => o.ChargeChoice).HasDefaultValue(OrderChargeChoice.Own);
        builder.Property(o => o.ChargeReason).HasMaxLength(500);
        builder.HasIndex(o => new { o.FundId, o.Status }).HasDatabaseName("IX_Orders_Fund");
        builder.HasIndex(o => o.SponsorshipId).HasDatabaseName("IX_Orders_SponsorshipId");
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(o => o.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class OrderLineConfiguration : IEntityTypeConfiguration<OrderLine>
{
    public void Configure(EntityTypeBuilder<OrderLine> builder)
    {
        builder.ToTable("OrderLines", Spn.Schema, t =>
        {
            t.HasCheckConstraint("CK_OrderLines_Enums", "\"FundedBy\" IN (1, 2, 3) AND \"Delivery\" IN (1, 2, 3) AND \"Amount\" >= 0");
            t.HasCheckConstraint("CK_OrderLines_Recipient", "(\"FamilyId\" IS NULL) <> (\"RecipientSupplierId\" IS NULL)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(l => l.Quantity).HasPrecision(18, 3);
        builder.Property(l => l.Amount).HasPrecision(18, 2);
        builder.Property(l => l.ProofFileName).HasMaxLength(255);
        builder.Property(l => l.DeliveryNote).HasMaxLength(500);

        // A due (assignment, date) is on at most one live order.
        builder.HasIndex(l => new { l.AssignmentId, l.DueDate }).IsUnique().HasFilter("\"IsLiveLine\"").HasDatabaseName("UX_OrderLines_Due_Live");
        builder.HasIndex(l => l.OrderId).HasDatabaseName("IX_OrderLines_OrderId");
        builder.HasIndex(l => l.FamilyId).HasDatabaseName("IX_OrderLines_FamilyId");
        builder.HasIndex(l => l.RecipientSupplierId).HasDatabaseName("IX_OrderLines_RecipientSupplierId");
        builder.HasIndex(l => new { l.SponsorshipId, l.MemberId }).HasDatabaseName("IX_OrderLines_Member");
        builder.HasOne<DisbursementOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<NeedAssignment>().WithMany().HasForeignKey(l => l.AssignmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

// PTY phase 2: who paid each cash line of an executed order, pocket by pocket.
internal sealed class OrderChargeConfiguration : IEntityTypeConfiguration<OrderCharge>
{
    public void Configure(EntityTypeBuilder<OrderCharge> builder)
    {
        builder.ToTable("OrderCharges", Spn.Schema, t =>
        {
            t.HasCheckConstraint("CK_OrderCharges_Payer", "(\"PayerKind\" = 1 AND \"SupplierId\" IS NOT NULL) OR (\"PayerKind\" = 2 AND \"SupplierId\" IS NULL)");
            t.HasCheckConstraint("CK_OrderCharges_Amount", "\"Amount\" > 0");
        });
        builder.ConfigureEntityConventions();
        builder.Property(c => c.Amount).HasPrecision(18, 2);
        builder.HasIndex(c => c.OrderId).HasDatabaseName("IX_OrderCharges_OrderId");
        builder.HasIndex(c => c.OrderLineId).HasDatabaseName("IX_OrderCharges_OrderLineId");
        builder.HasIndex(c => new { c.FundId, c.PartyAccountId }).HasDatabaseName("IX_OrderCharges_Pocket");
        builder.HasOne<DisbursementOrder>().WithMany().HasForeignKey(c => c.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrderLine>().WithMany().HasForeignKey(c => c.OrderLineId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SpnEventConfiguration : IEntityTypeConfiguration<SpnEvent>
{
    public void Configure(EntityTypeBuilder<SpnEvent> builder)
    {
        builder.ToTable("Events", Spn.Schema, t => t.HasCheckConstraint("CK_Events_Subject", "\"Subject\" BETWEEN 1 AND 5"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasMaxLength(50).IsRequired();
        builder.Property(e => e.NoteAr).HasMaxLength(500);
        builder.HasIndex(e => new { e.Subject, e.SubjectId }).HasDatabaseName("IX_Events_Subject");
        builder.HasIndex(e => e.SponsorshipId).HasDatabaseName("IX_Events_SponsorshipId");
        builder.HasIndex(e => e.FamilyId).HasDatabaseName("IX_Events_FamilyId");
        builder.HasIndex(e => e.RecipientSupplierId).HasDatabaseName("IX_Events_RecipientSupplierId");
    }
}
