namespace Notifications.Domain.Tests;

/// <summary>Who may act, more narrowly than by a permission (association_docs#297): each condition that is set must hold as well.</summary>
public sealed class WhoMayActTests
{
    private const int Kind = 31;
    private const string See = "Beneficiaries.Needs.View";
    private const string Health = "Beneficiaries.Members.Health";
    private const string Post = "Finance.Transactions.Submit";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly WhoMayAct SeeOnly = new([See]);
    private static readonly WaitingNow Record = new(Kind, Guid.NewGuid(), "أسرة أحمد", SeeOnly);

    [Fact]
    public void Every_one_of_the_further_permissions_is_needed_as_well()
    {
        Receiver all = Person(See, Health, Post);

        Assert.Equal([all.EmployeeId], Told(Record with { Who = SeeOnly with { AllOf = [Health, Post] } }, Person(See), Person(See, Health), Person(Health, Post), all));
    }

    [Fact]
    public void Only_the_person_it_names_and_only_with_its_permission()
    {
        (Receiver maker, Receiver without) = (Person(See), Person(Post));

        Assert.Equal([maker.EmployeeId], Told(Record with { Who = SeeOnly with { OnlyEmployeeId = maker.EmployeeId } }, Person(See), maker));
        Assert.Empty(Told(Record with { Who = SeeOnly with { OnlyEmployeeId = without.EmployeeId } }, Person(See), without));
    }

    [Fact]
    public void With_no_permission_asked_the_person_it_names_needs_none()
    {
        Receiver maker = Person();

        Assert.Equal([maker.EmployeeId], Told(Record with { Who = new([]) { OnlyEmployeeId = maker.EmployeeId } }, Person(See, Health, Post), maker));
    }

    [Fact]
    public void With_neither_a_permission_nor_a_person_nobody_is_told() =>
        Assert.Empty(Told(Record with { Who = new([]) }, Person(See, Health, Post)));

    [Fact]
    public void Only_who_reaches_its_fund()
    {
        (Guid fund, Guid other) = (Guid.NewGuid(), Guid.NewGuid());
        Receiver one = Person(See) with { Funds = Only(other, fund) };
        Receiver every = Person(See) with { Funds = All };

        Assert.Equal(
            [one.EmployeeId, every.EmployeeId],
            Told(Record with { Who = SeeOnly with { FundId = fund } }, Person(See), Person(See) with { Funds = Only(other) }, Person(Post) with { Funds = All }, one, every));
    }

    [Fact]
    public void Only_who_reaches_every_fund()
    {
        Receiver every = Person(See) with { Funds = All };

        Assert.Equal([every.EmployeeId], Told(Record with { Who = SeeOnly with { AllFunds = true } }, Person(See), Person(See) with { Funds = Only(Guid.NewGuid()) }, every));
    }

    [Fact]
    public void Only_whose_departments_hold_its_department()
    {
        (Guid department, Guid other) = (Guid.NewGuid(), Guid.NewGuid());
        Receiver manager = Person(See) with { Departments = Only(department) };
        Receiver every = Person(See) with { Departments = All };

        Assert.Equal(
            [manager.EmployeeId, every.EmployeeId],
            Told(Record with { Who = SeeOnly with { DepartmentId = department } }, Person(See), Person(See) with { Departments = Only(other), Funds = Only(department) }, manager, every));
    }

    [Fact]
    public void Two_conditions_must_both_hold()
    {
        var fund = Guid.NewGuid();
        Receiver both = Person(See, Health) with { Funds = Only(fund) };

        Assert.Equal(
            [both.EmployeeId],
            Told(Record with { Who = SeeOnly with { AllOf = [Health], FundId = fund } }, Person(See) with { Funds = Only(fund) }, Person(See, Health), both));
    }

    [Fact]
    public void A_record_that_moved_to_another_fund_is_read_by_the_people_of_that_fund_and_nobody_is_told_again()
    {
        (Guid before, Guid now) = (Guid.NewGuid(), Guid.NewGuid());
        Matter told = new(Record with { Who = SeeOnly with { FundId = before } }, Now.AddHours(-3));
        WaitingNow moved = Record with { Who = SeeOnly with { FundId = now } };
        Receiver reader = Person(See) with { Funds = Only(now) };

        Changes changes = Comparison.Compare([told], [new Answer([Kind], [moved])], [reader], Now);

        Assert.Empty(changes.Sent);
        Assert.Equal((told, moved.Who), Assert.Single(changes.Reassigned));
        told.Reassign(moved.Who);
        Assert.True(reader.MayActOn().Compile()(told));
        Assert.Empty(Comparison.Compare([told], [new Answer([Kind], [moved])], [reader], Now).Reassigned);
    }

    [Fact]
    public void Each_part_of_who_may_act_counts_when_two_are_compared()
    {
        WhoMayAct[] others =
        [
            new([Post]), SeeOnly with { AllOf = [Health] }, SeeOnly with { OnlyEmployeeId = Guid.NewGuid() }, SeeOnly with { FundId = Guid.NewGuid() },
            SeeOnly with { AllFunds = true }, SeeOnly with { DepartmentId = Guid.NewGuid() },
        ];

        Assert.Equal(typeof(WhoMayAct).GetProperties().Length, others.Length); // a new part is added here too
        Assert.All(others, other => Assert.NotEqual(SeeOnly, other));
        Assert.Equal(new([See]) { AllOf = [Health] }, SeeOnly with { AllOf = [Health] });
    }

    private static readonly Reached All = new(true, []);

    private static Reached Only(params Guid[] ids) => new(false, ids);

    private static IEnumerable<Guid> Told(WaitingNow record, params Receiver[] people) =>
        Comparison.Compare([], [new Answer([Kind], [record])], people, Now).Sent.Select(n => n.EmployeeId);

    private static Receiver Person(params string[] permissions) => new(Guid.NewGuid(), permissions.ToHashSet());
}
