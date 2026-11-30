using BuildingBlocks;
using Hr.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hr.Infrastructure.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.ConfigureEntityConventions();

        builder.Property(t => t.TokenHash).HasMaxLength(256).IsRequired();
        // The lookup a refresh call makes - find the row by the hash of the presented token.
        builder.HasIndex(t => t.TokenHash).IsUnique();

        // A3: matches AspNetUsers.SecurityStamp's own column length (Identity's default).
        builder.Property(t => t.SecurityStampSnapshot).HasMaxLength(256).IsRequired();

        builder.HasIndex(t => t.EmployeeId);

        // SEC-3: logout revokes every token of one session.
        builder.HasIndex(t => t.SessionId);

        builder.HasOne<Employee>().WithMany().HasForeignKey(t => t.EmployeeId).OnDelete(DeleteBehavior.Cascade);

        // FIX-2 (Part E): Postgres's own system column, no migration needed - a shadow uint property
        // mapped to it and marked IsRowVersion() (no dedicated Npgsql "UseXminAsConcurrencyToken"
        // helper exists in this provider version; this is the documented manual equivalent). A
        // revoke/rotate can race a concurrent revoke/rotate of the same row (A3's ChangePassword/
        // ResetEmployeePassword revoke-all-active-tokens and a live RefreshTokenHandler rotation
        // both touch the same employee's rows) - without this, EF Core's default last-write-wins
        // would let one silently overwrite the other's RevokedAt/ReplacedByTokenId instead of
        // surfacing the conflict.
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
