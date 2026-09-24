using Inventory.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        builder.ToTable("Settings");
        builder.HasKey(s => s.Key);
        builder.Property(s => s.Key).HasMaxLength(100);

        builder.Property(s => s.Value).HasMaxLength(500).IsRequired();
        builder.Property(s => s.Category).HasMaxLength(50).IsRequired();
        builder.Property(s => s.Description).HasMaxLength(500);

        // INV-FIX-5/M2, matching FIX-2/RefreshToken's own precedent: Postgres's own system
        // column, a shadow uint property marked IsRowVersion() (no dedicated Npgsql
        // "UseXminAsConcurrencyToken" helper in this provider version) - two concurrent writes to
        // the same setting key should conflict, not silently last-write-win.
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
