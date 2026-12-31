using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Notifications.Domain;

namespace Notifications.Infrastructure.Configurations;

internal sealed class MatterConfiguration : IEntityTypeConfiguration<Matter>
{
    public void Configure(EntityTypeBuilder<Matter> builder)
    {
        builder.ToTable("Matters");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.NameAr).IsRequired().UseCollation("ar_eg_icu");
        builder.ComplexProperty(m => m.Who, who =>
        {
            who.PrimitiveCollection(w => w.AnyOf).HasColumnName(nameof(WhoMayAct.AnyOf));
            who.PrimitiveCollection(w => w.AllOf).HasColumnName(nameof(WhoMayAct.AllOf));
            who.Property(w => w.OnlyEmployeeId).HasColumnName(nameof(WhoMayAct.OnlyEmployeeId));
            who.Property(w => w.FundId).HasColumnName(nameof(WhoMayAct.FundId));
            who.Property(w => w.AllFunds).HasColumnName(nameof(WhoMayAct.AllFunds));
            who.Property(w => w.DepartmentId).HasColumnName(nameof(WhoMayAct.DepartmentId));
        });

        // One open matter for a record; once it is solved the record can wait again.
        builder.HasIndex(m => new { m.Kind, m.RecordId }).IsUnique().HasFilter("\"SolvedAtUtc\" IS NULL");
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.HasMany(n => n.Matters).WithOne().HasForeignKey(l => l.NotificationId);
        builder.HasIndex(n => new { n.EmployeeId, n.SentAtUtc });
    }
}

internal sealed class NotificationMatterConfiguration : IEntityTypeConfiguration<NotificationMatter>
{
    public void Configure(EntityTypeBuilder<NotificationMatter> builder)
    {
        builder.ToTable("NotificationMatters");
        builder.HasKey(l => new { l.NotificationId, l.MatterId });
        builder.HasOne(l => l.Matter).WithMany().HasForeignKey(l => l.MatterId);
    }
}

internal sealed class MorningConfiguration : IEntityTypeConfiguration<Morning>
{
    public void Configure(EntityTypeBuilder<Morning> builder)
    {
        builder.ToTable("Mornings");
        builder.HasKey(m => m.Kind);
        builder.Property(m => m.Kind).ValueGeneratedNever();
    }
}

internal sealed class KindStartConfiguration : IEntityTypeConfiguration<KindStart>
{
    public void Configure(EntityTypeBuilder<KindStart> builder)
    {
        builder.ToTable("KindStarts");
        builder.HasKey(s => s.Kind);
        builder.Property(s => s.Kind).ValueGeneratedNever();
    }
}

internal sealed class KindOffConfiguration : IEntityTypeConfiguration<KindOff>
{
    public void Configure(EntityTypeBuilder<KindOff> builder)
    {
        builder.ToTable("KindsOff");
        builder.HasKey(k => new { k.EmployeeId, k.Kind });
    }
}

internal sealed class KindDaysConfiguration : IEntityTypeConfiguration<KindDays>
{
    public void Configure(EntityTypeBuilder<KindDays> builder)
    {
        builder.ToTable("Days");
        builder.HasKey(d => d.Kind);
        builder.Property(d => d.Kind).ValueGeneratedNever();
    }
}

internal sealed class CheckStateConfiguration : IEntityTypeConfiguration<CheckState>
{
    public void Configure(EntityTypeBuilder<CheckState> builder)
    {
        builder.ToTable("CheckState");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
    }
}
