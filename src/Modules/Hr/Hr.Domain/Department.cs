using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain;

/// <summary>
/// FR-EMP-001, FR-SCP-001: Employee to Department is the only hierarchy in the system, and
/// <see cref="ManagerId"/> is what gives a Manager scope over an employee (BR-012). No
/// <c>RequireAttendanceForLoginDefault</c> - it existed only to feed the attendance-gated login
/// policy this port does not have (see <see cref="Setting"/>'s own doc comment for the same
/// trim applied to the employee-level column).
/// <para>
/// <see cref="ManagerId"/> is a plain <c>Guid?</c> with no navigation to <c>Employee</c> - Guid,
/// not a cross-schema concern here (both types live in <c>hr</c>), but a navigation would tempt
/// bidirectional loading nothing needs; the id is enough for every consumer (H8's scope
/// narrowing, H10's assign/unassign).
/// </para>
/// </summary>
internal sealed class Department : Entity, IAuditable
{
    private Department()
    {
    }

    private Department(string code, string nameAr)
    {
        Code = code;
        NameAr = nameAr;
        // IsActive already defaults true from Entity's own constructor - nothing to set here.
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid? ManagerId { get; private set; }

    public static Result<Department> Create(string code, string nameAr)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Department(code, nameAr);
    }

    public Result Update(string code, string nameAr)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        Code = code;
        NameAr = nameAr;

        return Result.Success();
    }

    /// <summary>FR-SCP-001: this is what gives a Manager scope. The caller is responsible for
    /// bumping both the previous and the new manager's security stamp (H10).</summary>
    public void AssignManager(Guid? managerId) => ManagerId = managerId;

    /// <summary>BR-007: soft delete only, never a hard delete. Uses <c>Entity</c>'s own
    /// <c>SetActive</c> rather than a private field - no reason to duplicate what the base class
    /// already provides.</summary>
    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
