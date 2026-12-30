using System.Linq.Expressions;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Waiting;

namespace Hr.Application.Features.Waiting;

/// <summary>An employee as a notification names them: by the name of the employees page, never by their number, e-mail or phone.</summary>
/// <param name="PasswordSetAt">When the password they sign in with was set, by them or for them.</param>
internal sealed record NamedEmployee(Guid Id, string FullNameAr, Guid DepartmentId, DateTimeOffset? PasswordSetAt)
{
    /// <summary>Waits for who holds the permission and has this person's department in their scope.</summary>
    public WaitingRecord Waiting(int kind, string permission, DateOnly? date = null) => new(kind, Id, FullNameAr, [permission], date) { DepartmentId = DepartmentId };
}

/// <summary>What the sources of this module read: the employees who can sign in.</summary>
internal static class SignIns
{
#pragma warning disable AMS0002 // nobody is asking: the check tells each person only of the departments they reach (WaitingRecord.DepartmentId)
    public static IQueryable<Employee> Of(HrDbContext db) => db.Users.AsNoTracking().Where(e => e.HasSystemAccess);
#pragma warning restore AMS0002

    /// <summary>They must change a password that someone else set. Whoever sets a password leaves a row of that moment; a person's own that
    /// only grew old is stamped by the sign-in (<c>LoginHandler</c>) and leaves none.</summary>
    public static Expression<Func<Employee, bool>> HasGivenPassword(HrDbContext db) =>
        e => e.MustChangePassword && db.PasswordHistory.Any(h => h.UserId == e.Id && h.CreatedAt >= e.PasswordChangedAt);

    /// <summary>They must change their own password, because it grew old.</summary>
    public static Expression<Func<Employee, bool>> HasEndedPassword(HrDbContext db) =>
        e => e.MustChangePassword && !db.PasswordHistory.Any(h => h.UserId == e.Id && h.CreatedAt >= e.PasswordChangedAt);

    public static IQueryable<NamedEmployee> AsNamed(this IQueryable<Employee> employees) =>
        employees.Select(e => new NamedEmployee(e.Id, e.FirstNameAr + " " + e.LastNameAr, e.DepartmentId, e.PasswordChangedAt));
}
