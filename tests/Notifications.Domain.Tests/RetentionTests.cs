namespace Notifications.Domain.Tests;

/// <summary>What is deleted: a notification 90 days after its last matter was solved, or, when it only informs, after it was sent
/// (association_docs#292).</summary>
public sealed class RetentionTests
{
    private const int LowStock = 11;
    private const int OrderReceived = 16;

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NinetyDaysAgo = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LongAgo = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void It_is_over_90_days_after_the_last_of_its_matters_was_solved() =>
        Assert.True(IsOver(Sent(LowStock, LongAgo, Solved(LongAgo), Solved(NinetyDaysAgo))));

    [Fact]
    public void It_stays_until_then() =>
        Assert.False(IsOver(Sent(LowStock, LongAgo, Solved(LongAgo), Solved(NinetyDaysAgo.AddSeconds(1)))));

    [Fact]
    public void One_that_still_waits_stays_however_old() =>
        Assert.False(IsOver(Sent(LowStock, LongAgo, Solved(LongAgo), Waiting())));

    [Fact]
    public void One_that_only_informs_is_over_90_days_after_it_was_sent_whatever_its_records_do()
    {
        Assert.True(IsOver(Sent(OrderReceived, NinetyDaysAgo, Waiting())));
        Assert.True(IsOver(Sent(OrderReceived, NinetyDaysAgo, Solved(Now))));
        Assert.False(IsOver(Sent(OrderReceived, NinetyDaysAgo.AddSeconds(1), Solved(LongAgo))));
    }

    private static bool IsOver(Notification notification) => Retention.IsOver(Now, [OrderReceived]).Compile()(notification);

    private static Notification Sent(int kind, DateTimeOffset atUtc, params Matter[] matters) => new(Guid.NewGuid(), kind, matters, atUtc);

    private static Matter Waiting() => new(new WaitingNow(LowStock, Guid.NewGuid(), "أرز", new(["Inventory.PurchaseOrders.Manage"])), LongAgo);

    private static Matter Solved(DateTimeOffset atUtc)
    {
        Matter matter = Waiting();
        matter.Solve(atUtc);
        return matter;
    }
}
