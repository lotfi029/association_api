using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class HandledRequestConfiguration : IEntityTypeConfiguration<HandledRequest>
{
    public void Configure(EntityTypeBuilder<HandledRequest> b)
    {
        b.ToTable("HandledRequests");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).ValueGeneratedNever();
        b.Property(x => x.Step).HasMaxLength(HandledRequest.StepMaxLength).IsRequired();
        b.Property(x => x.Fingerprint).HasMaxLength(HandledRequest.FingerprintLength).IsRequired();
        b.Property(x => x.Answer).HasColumnType("jsonb").IsRequired();
    }
}
