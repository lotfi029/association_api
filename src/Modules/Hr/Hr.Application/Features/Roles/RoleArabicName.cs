using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hr.Application.Features.Roles;

/// <summary>The screens name a role in Arabic only, so no two roles may share an Arabic name (association_docs#186).</summary>
internal static class RoleArabicName
{
    /// <summary><paramref name="nameAr"/> is already trimmed; a stored name may be older than the trimming.</summary>
    public static Task<bool> IsUsedAsync(HrDbContext db, string nameAr, CancellationToken ct) =>
        db.Roles.AnyAsync(r => r.NameAr != null && r.NameAr.Trim() == nameAr, ct);

    /// <summary>Another role took the name after <see cref="IsUsedAsync"/> looked: the unique index of the same rule refused it.</summary>
    public static bool IsTaken(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UX_AspNetRoles_NameAr" };
}
