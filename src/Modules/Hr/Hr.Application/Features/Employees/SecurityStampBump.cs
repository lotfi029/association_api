using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// RV1 (HR-M3, N6): ends an employee's live tokens when their rights are REMOVED - a removed role,
/// a role losing permissions, a deny, a reset of an active grant. The per-request revalidation
/// (SEC-1/A2) compares the token's stamp with the stored one, so the next request is a 401. An
/// addition never bumps (it takes effect at the next refresh, ≤ 15 min), so editing a role never
/// signs the whole organisation out for a grant. Runs inside the command's own transaction (the
/// decorator's): a later failure rolls the bump back with everything else.
/// </summary>
internal static class SecurityStampBump
{
    public static async Task<Result> BumpAsync(UserManager<Employee> userManager, Employee employee)
    {
        // A null stamp means access was never granted: no token exists to end, and setting one
        // would make AssignRole's "access not granted" check (B1.1-1) wrongly pass.
        if (employee.SecurityStamp is null)
        {
            return Result.Success();
        }

        IdentityResult result = await userManager.UpdateSecurityStampAsync(employee);
        return result.Succeeded
            ? Result.Success()
            : Result.Failure(Error.FromException("Employee.SecurityStampFailed", string.Join("; ", result.Errors.Select(e => e.Description))));
    }

    public static async Task<Result> BumpAsync(UserManager<Employee> userManager, Guid employeeId)
    {
        Employee? employee = await userManager.FindByIdAsync(employeeId.ToString());
        return employee is null ? Result.Failure(EmployeeErrors.NotFound) : await BumpAsync(userManager, employee);
    }
}
