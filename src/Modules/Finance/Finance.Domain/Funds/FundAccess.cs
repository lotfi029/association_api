using SharedKernel;

namespace Finance.Domain.Funds;

/// <summary>
/// Plan §1, table 2 - the fund-scope source (D-FIN-19), the same composite-key shape as
/// <c>Kitchen.Domain.Kitchens.KitchenStaff</c>. A caller without <c>Finance.Funds.AllFunds</c> sees and operates only the
/// funds they have a row for. <see cref="EmployeeId"/> and <see cref="GrantedBy"/> are bare Guids into Hr - no foreign
/// key across schemas.
/// </summary>
internal sealed class FundAccess : IAuditable
{
    private FundAccess()
    {
    }

    private FundAccess(Guid fundId, Guid employeeId, Guid grantedBy, DateTime grantedAtUtc)
    {
        FundId = fundId;
        EmployeeId = employeeId;
        GrantedBy = grantedBy;
        GrantedAtUtc = grantedAtUtc;
    }

    public Guid FundId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public Guid GrantedBy { get; private set; }
    public DateTime GrantedAtUtc { get; private set; }

    public static FundAccess Grant(Guid fundId, Guid employeeId, Guid grantedBy, DateTime grantedAtUtc)
    {
        if (fundId == Guid.Empty)
        {
            throw new ArgumentException("Fund id is required.", nameof(fundId));
        }

        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("Employee id is required.", nameof(employeeId));
        }

        return new FundAccess(fundId, employeeId, grantedBy, grantedAtUtc);
    }
}
