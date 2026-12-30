using System.Globalization;

namespace Notifications.Domain.Tests;

/// <summary>The kinds that follow a date (association_docs#294): told in the morning, before the day and once when late.</summary>
public sealed class MorningTests
{
    private const int Return = 13;
    private const string Lend = "Inventory.Lending.Manage";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid Keeper = Guid.NewGuid();

    [Fact]
    public void Before_the_morning_a_new_record_is_not_told_and_a_finished_one_is_solved()
    {
        Matter finished = Told(Loan("أسرة أحمد"));

        Changes changes = Comparison.Compare([finished], [new Answer([Return], [Loan("أسرة سعيد")], Quiet: [Return])], [Person(Keeper, Lend)], Now);

        Assert.Same(finished, Assert.Single(changes.Solved));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Sent);
    }

    [Theory]
    [InlineData("2026-12-29", "2026-12-30T07:59:59", false)] // not yet
    [InlineData("2026-12-29", "2026-12-30T08:00:00", true)]
    [InlineData("2026-12-29", "2026-12-30T23:10:00", true)] // the server was down in the morning
    [InlineData("2026-12-30", "2026-12-30T08:00:10", false)] // told today
    [InlineData("2026-12-20", "2026-12-30T08:00:00", true)] // it was down for days
    [InlineData(null, "2026-12-30T07:00:00", false)] // never told: the first morning
    [InlineData(null, "2026-12-30T08:00:00", true)]
    public void The_morning_comes_once_a_day_from_its_hour_on(string? lastToldOn, string localNow, bool due)
    {
        DateOnly? toldOn = lastToldOn is null ? null : DateOnly.Parse(lastToldOn, CultureInfo.InvariantCulture);

        Assert.Equal(due, Morning.IsDue(toldOn, DateTime.Parse(localNow, CultureInfo.InvariantCulture), hour: 8));
    }

    [Fact]
    public void A_changed_date_is_new_and_what_was_told_of_the_old_one_is_solved()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Date = new DateOnly(2027, 1, 2) };
        Matter told = Told(loan);
        WaitingNow extended = loan with { Date = new DateOnly(2027, 1, 5) };

        Changes changes = Comparison.Compare([told], [new Answer([Return], [extended])], [Person(Keeper, Lend)], Now);

        Assert.Same(told, Assert.Single(changes.Solved));
        Matter opened = Assert.Single(changes.Opened);
        Assert.Equal((loan.RecordId, new DateOnly(2027, 1, 5)), (opened.RecordId, opened.Date));
        Assert.Same(opened, Assert.Single(Assert.Single(changes.Sent).Matters).Matter);
    }

    [Fact]
    public void A_record_that_became_late_moves_to_a_new_notification_and_the_earlier_one_left_empty_disappears()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Stage = Stage.Before };
        Matter told = Told(loan);
        Notification earlier = new(Keeper, Return, [told], Now.AddDays(-3), Stage.Before);

        Changes changes = Comparison.Compare([told], [new Answer([Return], [loan with { Stage = Stage.Late }])], [Person(Keeper, Lend)], Now, [earlier]);

        Assert.Equal((told, Stage.Late), Assert.Single(changes.Moved));
        Notification late = Assert.Single(changes.Sent);
        Assert.Equal((Keeper, Return, Stage.Late, Now, null), (late.EmployeeId, late.Kind, late.Stage, late.SentAtUtc, late.ReadAtUtc));
        Assert.Same(told, Assert.Single(late.Matters).Matter);
        Assert.Same(earlier, Assert.Single(changes.Emptied));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Solved);
    }

    [Fact]
    public void When_only_some_became_late_the_earlier_notification_stays_for_the_rest()
    {
        WaitingNow[] loans = [.. new[] { "أسرة أحمد", "أسرة سعيد" }.Select(name => Loan(name) with { Stage = Stage.Before })];
        Matter[] told = [.. loans.Select(Told)];
        Notification earlier = new(Keeper, Return, told, Now.AddDays(-3), Stage.Before);

        Changes changes = Comparison.Compare(told, [new Answer([Return], [loans[0] with { Stage = Stage.Late }, loans[1]])], [Person(Keeper, Lend)], Now, [earlier]);

        Assert.Equal([told[0]], Assert.Single(changes.Sent).Matters.Select(l => l.Matter));
        Assert.Empty(changes.Emptied);
        Assert.Equal((earlier.Id, told[0].Id), Assert.Single(changes.Left.Select(l => (l.NotificationId, l.MatterId))));
    }

    /// <summary>They see it when the permission is back, like everything they were told before they lost it.</summary>
    [Fact]
    public void Who_was_told_before_the_day_is_told_when_late_also_while_they_may_not_act()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Stage = Stage.Before };
        Matter told = Told(loan);
        (Guid suspended, Guid without) = (Guid.NewGuid(), Guid.NewGuid());
        Notification[] earlier = [new(suspended, Return, [told], Now.AddDays(-3), Stage.Before), new(without, Return, [told], Now.AddDays(-3), Stage.Before)];

        Changes changes = Comparison.Compare(
            [told], [new Answer([Return], [loan with { Stage = Stage.Late }, Loan("أسرة سعيد")])], [Person(Keeper, Lend), Person(without)], Now, earlier);

        Assert.Equal([suspended, without], changes.Sent.Where(n => n.EmployeeId != Keeper).Select(n => n.EmployeeId).OrderBy(id => id == without));
        Assert.All(changes.Sent.Where(n => n.EmployeeId != Keeper), n => Assert.Same(told, Assert.Single(n.Matters).Matter));
    }

    [Fact]
    public void One_morning_is_one_notification_for_what_is_near_and_one_for_what_is_late_each_with_the_days_it_was_sent_with()
    {
        WaitingNow[] waiting =
        [
            Loan("أسرة أحمد") with { Stage = Stage.Before, Days = 7 }, Loan("أسرة سعيد") with { Stage = Stage.Late },
            Loan("أسرة علي") with { Stage = Stage.Before, Days = 7 },
        ];
        Matter turned = Told(waiting[1] with { Stage = Stage.Before });
        WaitingNow alsoLate = Loan("أسرة مينا") with { Stage = Stage.Late };

        Changes changes = Comparison.Compare([turned], [new Answer([Return], [.. waiting, alsoLate])], [Person(Keeper, Lend)], Now);

        Assert.Equal([(Stage.Before, (int?)7, 2), (Stage.Late, null, 2)], changes.Sent.OrderBy(n => n.Stage).Select(n => (n.Stage, n.Days, n.Matters.Count)));
    }

    [Fact]
    public void Before_the_morning_nothing_becomes_late()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Stage = Stage.Before };

        Changes changes = Comparison.Compare([Told(loan)], [new Answer([Return], [loan with { Stage = Stage.Late }], Quiet: [Return])], [Person(Keeper, Lend)], Now);

        Assert.Empty(changes.Moved);
        Assert.Empty(changes.Sent);
        Assert.Empty(changes.Solved);
    }

    [Fact]
    public void A_changed_date_is_new_also_within_24_hours()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Date = new DateOnly(2027, 1, 2) };
        Matter told = Solved(loan);

        Changes changes = Comparison.Compare([told], [new Answer([Return], [loan with { Date = new DateOnly(2027, 1, 5) }])], [Person(Keeper, Lend)], Now);

        Assert.Empty(changes.Reopened);
        Assert.Equal(new DateOnly(2027, 1, 5), Assert.Single(changes.Opened).Date);
        Assert.Single(changes.Sent);
    }

    [Fact]
    public void A_date_that_was_told_after_another_does_not_bring_the_other_back()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Date = new DateOnly(2027, 1, 2) };
        Matter first = Solved(loan, hoursAgo: 5);
        Matter second = Solved(loan with { Date = new DateOnly(2027, 1, 5) }, hoursAgo: 1);

        Changes changes = Comparison.Compare([first, second], [new Answer([Return], [loan])], [Person(Keeper, Lend)], Now);

        Assert.Empty(changes.Reopened);
        Assert.Single(changes.Opened);
    }

    [Fact]
    public void The_same_date_back_within_24_hours_reopens_before_the_morning_and_nobody_is_told()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Date = new DateOnly(2027, 1, 2), Stage = Stage.Before };
        Matter returned = Solved(loan);

        Changes changes = Comparison.Compare([returned], [new Answer([Return], [loan], Quiet: [Return])], [Person(Keeper, Lend)], Now);

        Assert.Same(returned, Assert.Single(changes.Reopened));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Sent);
    }

    [Fact]
    public void One_that_comes_back_late_reopens_and_moves_to_a_late_notification()
    {
        WaitingNow loan = Loan("أسرة أحمد") with { Stage = Stage.Before };
        Matter returned = Solved(loan);
        Notification earlier = new(Keeper, Return, [returned], Now.AddDays(-3), Stage.Before);

        Changes changes = Comparison.Compare([returned], [new Answer([Return], [loan with { Stage = Stage.Late }])], [Person(Keeper, Lend)], Now, [earlier]);

        Assert.Same(returned, Assert.Single(changes.Reopened));
        Assert.Equal((returned, Stage.Late), Assert.Single(changes.Moved));
        Assert.Equal(Stage.Late, Assert.Single(changes.Sent).Stage);
        Assert.Same(earlier, Assert.Single(changes.Emptied));
    }

    private static WaitingNow Loan(string nameAr) => new(Return, Guid.NewGuid(), nameAr, [Lend]);

    private static Matter Told(WaitingNow record) => new(record.Kind, record.RecordId, record.NameAr, record.AnyOf, Now.AddDays(-3), record.Date, record.Stage);

    private static Matter Solved(WaitingNow record, int hoursAgo = 2)
    {
        Matter matter = Told(record);
        matter.Solve(Now.AddHours(-hoursAgo));
        return matter;
    }

    private static Receiver Person(Guid id, params string[] permissions) => new(id, permissions.ToHashSet());
}
