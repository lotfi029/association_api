namespace Notifications.Domain.Tests;

/// <summary>What was told against what waits now (association_docs#292): old state and answers in, changes out.</summary>
public sealed class ComparisonTests
{
    private const int LowStock = 11;
    private const int Transfer = 12;
    private const string Order = "Inventory.PurchaseOrders.Manage";
    private const string Receive = "Inventory.StockEntries.Receive";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Keeper = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly Guid Cook = Guid.NewGuid();

    [Fact]
    public void A_new_record_is_told_to_each_person_who_may_act_on_it_and_to_nobody_else()
    {
        WaitingNow rice = Low("أرز");

        Changes changes = Comparison.Compare([], [Answered([LowStock], rice)], [Person(Keeper, Order), Person(Manager, Order, Receive), Person(Cook, Receive)], Now);

        Matter opened = Assert.Single(changes.Opened);
        Assert.Equal((LowStock, rice.RecordId, "أرز", Now, null), (opened.Kind, opened.RecordId, opened.NameAr, opened.OpenedAtUtc, opened.SolvedAtUtc));
        Assert.Equal([Keeper, Manager], changes.Sent.Select(n => n.EmployeeId));
        Assert.All(changes.Sent, n => Assert.Same(opened, Assert.Single(n.Matters).Matter));
        Assert.All(changes.Sent, n => Assert.Equal((LowStock, Now, null), (n.Kind, n.SentAtUtc, n.ReadAtUtc)));
        Assert.Empty(changes.Solved);
    }

    [Fact]
    public void Several_new_records_of_one_kind_in_one_check_are_one_notification_for_each_person()
    {
        Changes changes = Comparison.Compare([], [Answered([LowStock], Low("أرز"), Low("سكر"), Low("زيت"))], [Person(Keeper, Order)], Now);

        Assert.Equal(3, changes.Opened.Count);
        Notification sent = Assert.Single(changes.Sent);
        Assert.Equal(changes.Opened, sent.Matters.Select(m => m.Matter));
    }

    [Fact]
    public void Two_kinds_in_one_check_are_two_notifications()
    {
        WaitingNow transfer = new(Transfer, Guid.NewGuid(), "ت-5", [Order]);

        Changes changes = Comparison.Compare([], [Answered([LowStock, Transfer], Low("أرز"), transfer)], [Person(Keeper, Order)], Now);

        Assert.Equal([LowStock, Transfer], changes.Sent.Select(n => n.Kind));
    }

    [Fact]
    public void A_record_that_still_waits_is_not_told_again()
    {
        WaitingNow rice = Low("أرز");
        Matter told = Told(rice);

        Changes changes = Comparison.Compare([told], [Answered([LowStock], rice)], [Person(Keeper, Order)], Now);

        NothingChanged(changes);
    }

    private static void NothingChanged(Changes changes)
    {
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Solved);
        Assert.Empty(changes.Sent);
    }

    private static Matter Told(WaitingNow record) => new(record.Kind, record.RecordId, record.NameAr, record.AnyOf, Now.AddHours(-3));

    [Fact]
    public void A_record_that_no_longer_waits_is_solved_and_nobody_is_told()
    {
        WaitingNow sugar = Low("سكر");
        Matter rice = Told(Low("أرز"));

        Changes changes = Comparison.Compare([rice, Told(sugar)], [Answered([LowStock], sugar)], [Person(Keeper, Order)], Now);

        Assert.Same(rice, Assert.Single(changes.Solved));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Sent);
    }

    [Fact]
    public void A_failed_answer_changes_nothing_for_its_kinds()
    {
        Changes changes = Comparison.Compare([Told(Low("أرز"))], [], [Person(Keeper, Order)], Now);

        NothingChanged(changes);
    }

    [Fact]
    public void A_failed_answer_does_not_hold_back_the_kinds_of_the_others()
    {
        Matter transfer = Told(new(Transfer, Guid.NewGuid(), "ت-5", [Receive]));
        Matter rice = Told(Low("أرز"));

        Changes changes = Comparison.Compare([transfer, rice], [Answered([LowStock], Low("زيت"))], [Person(Keeper, Order)], Now);

        Assert.Same(rice, Assert.Single(changes.Solved));
        Assert.Equal("زيت", Assert.Single(changes.Opened).NameAr);
    }

    [Fact]
    public void A_record_that_nobody_may_act_on_is_kept_so_that_it_is_not_news_to_a_later_holder()
    {
        WaitingNow rice = Low("أرز");
        Changes first = Comparison.Compare([], [Answered([LowStock], rice)], [Person(Cook, Receive)], Now);

        Assert.Single(first.Opened);
        Assert.Empty(first.Sent);
        NothingChanged(Comparison.Compare(first.Opened, [Answered([LowStock], rice)], [Person(Keeper, Order)], Now));
    }

    [Fact]
    public void A_record_that_is_in_the_answer_twice_is_told_once()
    {
        WaitingNow rice = Low("أرز");

        Changes changes = Comparison.Compare([], [Answered([LowStock], rice, rice)], [Person(Keeper, Order)], Now);

        Assert.Single(changes.Opened);
        Assert.Single(Assert.Single(changes.Sent).Matters);
    }

    private static WaitingNow Low(string nameAr) => new(LowStock, Guid.NewGuid(), nameAr, [Order]);

    private static Answer Answered(int[] kinds, params WaitingNow[] records) => new(kinds, records);

    private static Receiver Person(Guid id, params string[] permissions) => new(id, permissions.ToHashSet());
}
