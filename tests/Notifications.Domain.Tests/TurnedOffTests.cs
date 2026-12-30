namespace Notifications.Domain.Tests;

/// <summary>A kind a person turned off (association_docs#296): nothing new of it reaches that person, and what they have stays.</summary>
public sealed class TurnedOffTests
{
    private const int LowStock = 11;
    private const int Return = 13;
    private const string Act = "Inventory.Lending.Manage";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Keeper = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid();

    [Fact]
    public void A_new_record_reaches_everyone_but_the_person_who_turned_its_kind_off_and_their_other_kinds_go_on()
    {
        Changes changes = Comparison.Compare(
            [], [new Answer([LowStock], [Record(LowStock)]), new Answer([Return], [Record(Return)])], [Person(Keeper), Person(Manager)], Now,
            turnedOff: new HashSet<(Guid, int)> { (Keeper, LowStock) });

        Assert.Equal([(Keeper, Return), (Manager, LowStock), (Manager, Return)], changes.Sent.Select(n => (n.EmployeeId, n.Kind)));
    }

    [Fact]
    public void A_record_that_became_late_leaves_the_earlier_notification_of_who_turned_it_off_as_it_is()
    {
        WaitingNow loan = Record(Return) with { Stage = Stage.Before };
        Matter told = new(Return, loan.RecordId, loan.NameAr, loan.AnyOf, Now.AddDays(-3), stage: Stage.Before);
        Notification kept = new(Keeper, Return, [told], Now.AddDays(-3), Stage.Before);
        Notification replaced = new(Manager, Return, [told], Now.AddDays(-3), Stage.Before);

        Changes changes = Comparison.Compare(
            [told], [new Answer([Return], [loan with { Stage = Stage.Late }])], [Person(Keeper), Person(Manager)], Now, [kept, replaced],
            turnedOff: new HashSet<(Guid, int)> { (Keeper, Return) });

        Assert.Equal(Manager, Assert.Single(changes.Sent).EmployeeId);
        Assert.Same(replaced, Assert.Single(changes.Emptied));
        Assert.Empty(changes.Left);
    }

    private static WaitingNow Record(int kind) => new(kind, Guid.NewGuid(), "أسرة أحمد", [Act]);

    private static Receiver Person(Guid id) => new(id, new HashSet<string> { Act });
}
