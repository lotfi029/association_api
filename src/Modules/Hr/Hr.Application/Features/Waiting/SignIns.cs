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

    public static IQueryable<NamedEmployee> AsNamed(this IQueryable<Employee> employees) =>
        employees.Select(e => new NamedEmployee(e.Id, e.FirstNameAr + " " + e.LastNameAr, e.DepartmentId, e.PasswordChangedAt));
}
