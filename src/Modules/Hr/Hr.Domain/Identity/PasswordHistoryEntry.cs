using Hr.Domain.Errors;
using SharedKernel;
namespace Hr.Domain.Identity;

/// <summary>Persistence shape for the password-reuse policy (FR-ACT-005). The change-password
/// flow (H3) is this table's writer.</summary>
internal sealed class PasswordHistoryEntry
{
    private PasswordHistoryEntry()
    {
    }

    public long Id { get; private set; }
    public Guid UserId { get; private set; }
    public string PasswordHash { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    public Employee User { get; private set; } = null!;

    /// <summary>Records a password hash the user has just started using, so a future change can
    /// reject reuse against it.</summary>
    public static Result<PasswordHistoryEntry> Record(Guid userId, string passwordHash, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(passwordHash))
        {
            return DomainErrors.ValueRequired;
        }

        return new PasswordHistoryEntry
        {
            UserId = userId,
            PasswordHash = passwordHash,
            CreatedAt = now,
        };
    }
}
