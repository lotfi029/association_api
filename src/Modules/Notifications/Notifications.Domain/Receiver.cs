using System.Linq.Expressions;

namespace Notifications.Domain;

/// <summary>What a person reaches of one sort of thing now: all of them, or only these.</summary>
internal sealed record Reached(bool All, IReadOnlyCollection<Guid> Ids)
{
    public static readonly Reached Nothing = new(false, []);
}

/// <summary>Someone who can be told and may read, with what they hold and reach now. «مدير النظام» is one like any other.</summary>
internal sealed record Receiver(Guid EmployeeId, IReadOnlySet<string> Permissions)
{
    public Reached Funds { get; init; } = Reached.Nothing;
    public Reached Departments { get; init; } = Reached.Nothing;

    /// <summary>The one rule of who is told of a matter and who may read it: the comparison compiles it, and the database runs it as it
    /// is written here for every read.</summary>
    public Expression<Func<Matter, bool>> MayActOn()
    {
        Guid me = EmployeeId;
        List<string> held = [.. Permissions];
        (bool everyFund, List<Guid> funds) = (Funds.All, [.. Funds.Ids]);
        (bool everyDepartment, List<Guid> departments) = (Departments.All, [.. Departments.Ids]);
        return m =>
            (m.Who.AnyOf.Any(p => held.Contains(p)) || m.Who.AnyOf.Length == 0 && m.Who.OnlyEmployeeId != null)
            && m.Who.AllOf.All(p => held.Contains(p))
            && (m.Who.OnlyEmployeeId == null || m.Who.OnlyEmployeeId == me)
            && (m.Who.FundId == null || everyFund || funds.Contains(m.Who.FundId.Value))
            && (!m.Who.AllFunds || everyFund)
            && (m.Who.DepartmentId == null || everyDepartment || departments.Contains(m.Who.DepartmentId.Value));
    }
}
