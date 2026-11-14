using BuildingBlocks;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Seasons;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>SE-A1 (N1): <c>SEA_0001</c> numbering (sequence <c>kit.sea_number_seq</c>, created by the
/// migration like every other kit sequence); one Active season per kitchen (partial unique index).</summary>
internal sealed class SeasonConfiguration : IEntityTypeConfiguration<Season>
{
    public void Configure(EntityTypeBuilder<Season> builder)
    {
        builder.ToTable("Seasons", t => t.HasCheckConstraint("CK_Seasons_Dates", "\"EndDate\" >= \"StartDate\""));
        builder.ConfigureEntityConventions();

        builder.Property(s => s.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(s => s.Code).IsUnique();
        builder.Property(s => s.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(s => s.Status).HasConversion<byte>();
        builder.Property(s => s.CloseNotes).HasMaxLength(1000);

        builder.Property(s => s.Description).HasMaxLength(1000);
        builder.Property(s => s.CancelReason).HasMaxLength(500);
        builder.HasOne<Season>().WithMany().HasForeignKey(s => s.CarryOverToSeasonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(s => s.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => s.KitchenId);
        builder.HasIndex(s => s.KitchenId, "UX_Seasons_Kitchen_Active")
            .IsUnique()
            .HasFilter($"\"Status\" = {(byte)SeasonStatus.Active}");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>SE-A1 (N2): unique per (season, supplier, role); <c>SupplierId</c> is a bare Guid (no FK
/// across schemas).</summary>
internal sealed class SeasonSponsorConfiguration : IEntityTypeConfiguration<SeasonSponsor>
{
    public void Configure(EntityTypeBuilder<SeasonSponsor> builder)
    {
        builder.ToTable("SeasonSponsors");
        builder.ConfigureEntityConventions();

        builder.Property(s => s.Role).HasConversion<byte>();
        builder.Property(s => s.ContributionAr).HasMaxLength(500).UseCollation("ar_eg_icu");
        builder.Property(s => s.PledgedAmount).HasPrecision(18, 2);
        builder.Property(s => s.Notes).HasMaxLength(1000);

        builder.HasOne<Season>().WithMany().HasForeignKey(s => s.SeasonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.SeasonId, s.SupplierId, s.Role }).IsUnique();
        builder.HasIndex(s => s.SupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>SE-A3 (F9): frozen R2 payloads (jsonb), one Summary row and one row per sponsor, per closed season.</summary>
internal sealed class SeasonReportSnapshotConfiguration : IEntityTypeConfiguration<SeasonReportSnapshot>
{
    public void Configure(EntityTypeBuilder<SeasonReportSnapshot> builder)
    {
        builder.ToTable("SeasonReportSnapshots");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Section).HasMaxLength(20).IsRequired();
        builder.Property(s => s.PayloadJson).HasColumnType("jsonb").IsRequired();

        builder.HasOne<Season>().WithMany().HasForeignKey(s => s.SeasonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.SeasonId, s.Section, s.SupplierId });
    }
}
