using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain.Identity;

/// <summary>
/// Per-user permission exception (ACCESS-MANAGEMENT §2, §5.2). A claim row cannot record why an
/// exception was made, who authorized it, or when it lapses - that is what this entity is for.
/// </summary>
internal sealed class UserPermissionOverride : Entity, IAuditable
{
    private UserPermissionOverride()
    {
    }

    private UserPermissionOverride(
        Guid userId, string permission, bool isGranted, Guid grantedById, string reason, DateTimeOffset? expiresAt)
    {
        UserId = userId;
        Permission = permission;
        IsGranted = isGranted;
        GrantedById = grantedById;
        Reason = reason;
        ExpiresAt = expiresAt;
    }

    public Guid UserId { get; private set; }
    public string Permission { get; private set; } = null!;
    public bool IsGranted { get; private set; }
    public string? Reason { get; private set; }
    public Guid GrantedById { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }

    /// <summary>Not used without a sweep job (B2's deliberate scope trim - see PROGRESS.md).
    /// Kept as a column so a future sweep job has somewhere to record having handled a row;
    /// nothing sets it today. Correctness never depends on it - see <see cref="IsExpired"/>.</summary>
    public bool ExpirySwept { get; private set; }

    public Employee User { get; private set; } = null!;
    public Employee GrantedBy { get; private set; } = null!;

    /// <summary>Server time throughout (BR-014). Evaluated at read time, not maintained as a
    /// flag: a lapsed grant stops working the moment it lapses whether or not a sweep job has
    /// ever run (ACCESS-MANAGEMENT §6.1) - this is the correctness leg H5's token-expiry design
    /// depends on.</summary>
    public bool IsExpired(DateTimeOffset now) => ExpiresAt.HasValue && now > ExpiresAt.Value;

    public bool IsLive(DateTimeOffset now) => !IsExpired(now);

    /// <summary>G7 (FR-ROL-009): an override cannot be created already lapsed. An admin
    /// genuinely can attempt this - an expected business failure (400), never a thrown
    /// exception.</summary>
    public static Result<UserPermissionOverride> Grant(
        Guid userId, string permission, Guid grantedById, string reason, DateTimeOffset now, DateTimeOffset? expiresAt = null)
    {
        Error? validation = Validate(reason, expiresAt, now);
        if (validation is not null)
        {
            return Result.Failure<UserPermissionOverride>(validation);
        }

        return new UserPermissionOverride(userId, permission, true, grantedById, reason, expiresAt);
    }

    /// <summary>G7: an override cannot be created already lapsed.</summary>
    public static Result<UserPermissionOverride> Deny(
        Guid userId, string permission, Guid grantedById, string reason, DateTimeOffset now, DateTimeOffset? expiresAt = null)
    {
        Error? validation = Validate(reason, expiresAt, now);
        if (validation is not null)
        {
            return Result.Failure<UserPermissionOverride>(validation);
        }

        return new UserPermissionOverride(userId, permission, false, grantedById, reason, expiresAt);
    }

    /// <summary>
    /// Granting a permission already denied for this user (or the reverse) flips this single
    /// row's <see cref="IsGranted"/> - grant+deny is unrepresentable (unique on user+permission,
    /// <see cref="IsGranted"/> a plain boolean), so this is always an update, never a second
    /// insert. Re-activates a previously-swept row.
    /// </summary>
    public Result ChangeGrant(bool isGranted, string reason, Guid grantedById, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        Error? validation = Validate(reason, expiresAt, now);
        if (validation is not null)
        {
            return Result.Failure(validation);
        }

        IsGranted = isGranted;
        Reason = reason;
        GrantedById = grantedById;
        ExpiresAt = expiresAt;
        ExpirySwept = false;
        return Result.Success();
    }

    public void MarkSwept() => ExpirySwept = true;

    private static Error? Validate(string reason, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        // FR-ROL-008: reason is mandatory on grant and deny, even though the column is nullable -
        // enforced here, the one place every path passes through.
        if (string.IsNullOrWhiteSpace(reason))
        {
            return PermissionErrors.ReasonRequired;
        }

        if (expiresAt is { } exp && exp <= now)
        {
            return PermissionErrors.ExpiryMustBeInFuture;
        }

        return null;
    }
}
