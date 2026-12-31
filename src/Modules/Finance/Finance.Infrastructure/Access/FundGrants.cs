namespace Finance.Infrastructure.Access;

/// <summary>One employee who reaches one fund.</summary>
internal sealed record FundGrant(Guid EmployeeId, Guid FundId);

/// <summary>The funds given to employees by name (<c>fin.FundAccess</c>), in one place. Access to a fund covers its pockets: they have no
/// list of their own.</summary>
internal static class FundGrants
{
    public static IQueryable<FundGrant> Of(FinanceDbContext db, IReadOnlyCollection<Guid> employeeIds) =>
        from access in db.FundAccess
        where employeeIds.Contains(access.EmployeeId)
        from fund in db.Funds
        where fund.Id == access.FundId || fund.ParentFundId == access.FundId
        select new FundGrant(access.EmployeeId, fund.Id);
}
