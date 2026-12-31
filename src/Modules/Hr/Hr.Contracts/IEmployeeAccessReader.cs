namespace Hr.Contracts;

/// <summary>Who may act now, for a module that has to tell people without a request of theirs (association_docs#292): each active
/// employee with sign-in, and the permissions they hold this moment, by the rule every request is checked with - roles, implied
/// permissions, exceptions and denials.</summary>
public interface IEmployeeAccessReader
{
    Task<IReadOnlyList<EmployeeAccess>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Null when they may not act at all: suspended, left, or without sign-in.</summary>
    Task<EmployeeAccess?> GetAsync(Guid employeeId, CancellationToken ct = default);
}

/// <param name="IsAdmin">They hold «مدير النظام».</param>
public sealed record EmployeeAccess(Guid EmployeeId, bool IsAdmin, IReadOnlySet<string> Permissions)
{
    /// <summary>When their password was last changed or reset; null when it never was. Every session from before it has ended.</summary>
    public DateTimeOffset? PasswordChangedAtUtc { get; init; }

    /// <summary>Too many wrong passwords: they may not sign in for a while. What they hold stays.</summary>
    public bool IsLockedOut { get; init; }
}
