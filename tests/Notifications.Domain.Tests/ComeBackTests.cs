namespace Notifications.Domain.Tests;

/// <summary>A record that waits again after it was solved (association_docs#292): within 24 hours it is the same matter, after that a
/// new one.</summary>
public sealed class ComeBackTests
{
    private const int LowStock = 11;
    private const string Order = "Inventory.PurchaseOrders.Manage";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly WaitingNow Rice = new(LowStock, Guid.NewGuid(), "أرز", [Order]);
    private static readonly Receiver Keeper = new(Guid.NewGuid(), new HashSet<string> { Order });

    [Fact]
    public void Back_within_24_hours_reopens_the_same_matter_and_nobody_is_told()
    {
        Matter rice = SolvedAt(Now.AddHours(-24).AddSeconds(1));

        Changes changes = Comparison.Compare([rice], [Waits(Rice)], [Keeper], Now);

        Assert.Same(rice, Assert.Single(changes.Reopened));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Sent);
        Assert.Empty(changes.Solved);
    }

    [Fact]
    public void Back_after_24_hours_is_a_new_matter_and_a_new_notification()
    {
        Matter rice = SolvedAt(Now.AddHours(-24));

        Changes changes = Comparison.Compare([rice], [Waits(Rice)], [Keeper], Now);

        Assert.Empty(changes.Reopened);
        Matter opened = Assert.Single(changes.Opened);
        Assert.NotSame(rice, opened);
        Assert.Same(opened, Assert.Single(Assert.Single(changes.Sent).Matters).Matter);
    }

    [Fact]
    public void Only_the_last_matter_of_a_record_reopens()
    {
        Matter last = SolvedAt(Now.AddHours(-1));

        Changes changes = Comparison.Compare([SolvedAt(Now.AddHours(-5)), last, SolvedAt(Now.AddHours(-3))], [Waits(Rice)], [Keeper], Now);

        Assert.Same(last, Assert.Single(changes.Reopened));
    }

    [Fact]
    public void Nothing_reopens_beside_a_matter_that_is_open()
    {
        Matter open = new(Rice.Kind, Rice.RecordId, Rice.NameAr, Rice.AnyOf, Now.AddHours(-1));

        Changes changes = Comparison.Compare([SolvedAt(Now.AddHours(-2)), open], [Waits(Rice)], [Keeper], Now);

        Assert.Empty(changes.Reopened);
        Assert.Empty(changes.Opened);
    }

    [Fact]
    public void A_reopened_matter_waits_again_for_who_read_it_and_is_solved_from_its_second_time_on()
    {
        Matter rice = SolvedAt(Now.AddHours(-2));
        Notification notification = new(Keeper.EmployeeId, LowStock, [rice], Now.AddHours(-5));
        notification.Read(Now.AddHours(-4));

        rice.Reopen();

        Assert.Null(rice.SolvedAtUtc);
        Assert.Equal(Now.AddHours(-4), notification.ReadAtUtc);
        rice.Solve(Now);
        Assert.Equal(Now, rice.SolvedAtUtc);
    }

    private static Matter SolvedAt(DateTimeOffset atUtc)
    {
        Matter matter = new(Rice.Kind, Rice.RecordId, Rice.NameAr, Rice.AnyOf, atUtc.AddHours(-3));
        matter.Solve(atUtc);
        return matter;
    }

    private static Answer Waits(params WaitingNow[] records) => new([LowStock], records);
}
