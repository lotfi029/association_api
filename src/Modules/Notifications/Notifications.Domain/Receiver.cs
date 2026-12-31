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

    /// <summary>The one rule of who is told of a matter and who may read it, as the database runs it for every read of this person.</summary>
    public Expression<Func<Matter, bool>> MayActOn()
    {
        Asked asked = new(this);
        ParameterExpression matter = Rule.Parameters[0];
        // The person's own values, held by an object as those of a lambda written here would be: EF sends each as a parameter.
        return Expression.Lambda<Func<Matter, bool>>(new Replaced(Rule.Parameters[1], Expression.Constant(asked)).Visit(Rule.Body), matter);
    }

    /// <summary>The same rule, for the comparison: it is compiled once and not again for each person, which cost more than the whole rest of
    /// a comparison (association_docs#304).</summary>
    public Func<Matter, bool> MayAct()
    {
        Asked asked = new(this);
        return matter => Compiled(matter, asked);
    }

    private static readonly Expression<Func<Matter, Asked, bool>> Rule = (m, who) =>
        (m.Who.AnyOf.Any(p => who.Held.Contains(p)) || m.Who.AnyOf.Length == 0 && m.Who.OnlyEmployeeId != null)
        && m.Who.AllOf.All(p => who.Held.Contains(p))
        && (m.Who.OnlyEmployeeId == null || m.Who.OnlyEmployeeId == who.Me)
        && (m.Who.FundId == null || who.EveryFund || who.Funds.Contains(m.Who.FundId.Value))
        && (!m.Who.AllFunds || who.EveryFund)
        && (m.Who.DepartmentId == null || who.EveryDepartment || who.Departments.Contains(m.Who.DepartmentId.Value));

    private static readonly Func<Matter, Asked, bool> Compiled = Rule.Compile();

    /// <summary>The person as the rule reads them, in lists, which the database takes as arrays.</summary>
    private sealed class Asked(Receiver person)
    {
        public readonly Guid Me = person.EmployeeId;
        public readonly List<string> Held = [.. person.Permissions];
        public readonly bool EveryFund = person.Funds.All;
        public readonly List<Guid> Funds = [.. person.Funds.Ids];
        public readonly bool EveryDepartment = person.Departments.All;
        public readonly List<Guid> Departments = [.. person.Departments.Ids];
    }

    private sealed class Replaced(ParameterExpression parameter, Expression by) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? by : node;
    }
}
