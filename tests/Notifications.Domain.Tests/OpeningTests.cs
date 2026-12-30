namespace Notifications.Domain.Tests;

/// <summary>The center is opened for everyone (association_docs#304): their first morning tells them what is already open, once, and
/// nobody is told again of what they have.</summary>
public sealed class OpeningTests
{
    private const int LowStock = 11;
    private const int Return = 13;
    private const string Act = "Inventory.Lending.Manage";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly Guid Keeper = Guid.NewGuid();

    [Fact]
    public void What_is_open_is_told_in_one_notification_to_who_may_act_and_not_to_who_has_it()
    {
        WaitingNow[] items = [Record(LowStock, "أرز"), Record(LowStock, "سكر")];
        Matter[] told = [Told(items[0]), Told(items[1])];
        Receiver cook = new(Guid.NewGuid(), new HashSet<string>());

        Changes changes = Comparison.Compare(
            told, [new Answer([LowStock], items, CatchUp: [LowStock])], [Person(Admin), Person(Keeper), cook], Now, [Has(Admin, told)]);

        Notification sent = Assert.Single(changes.Sent);
        Assert.Equal((Keeper, LowStock, Now), (sent.EmployeeId, sent.Kind, sent.SentAtUtc));
        Assert.Equal(told, sent.Matters.Select(l => l.Matter));
        Assert.Empty(changes.Opened);
        Assert.Empty(changes.Emptied);
        Assert.Empty(changes.Left);
    }

    [Fact]
    public void It_is_one_notification_for_a_kind_and_stage_with_what_is_new_that_morning_and_what_became_late()
    {
        WaitingNow near = Record(Return, "أسرة أحمد") with { Stage = Stage.Before, Days = 7 };
        WaitingNow late = Record(Return, "أسرة سعيد") with { Stage = Stage.Late };
        WaitingNow turned = Record(Return, "أسرة علي") with { Stage = Stage.Before };
        Matter[] told = [Told(near), Told(late), Told(turned)];
        WaitingNow[] now = [near, late, turned with { Stage = Stage.Late }, Record(Return, "أسرة مينا") with { Stage = Stage.Before, Days = 7 }];

        Changes changes = Comparison.Compare(
            told, [new Answer([Return], now, CatchUp: [Return])], [Person(Admin), Person(Keeper)], Now, [Has(Admin, told[0], told[2]), Has(Admin, told[1])]);

        Assert.Equal([(Stage.Before, (int?)7, "أسرة أحمد أسرة مينا"), (Stage.Late, null, "أسرة سعيد أسرة علي")], Texts(changes, Keeper));
        Assert.Equal([(Stage.Before, (int?)7, "أسرة مينا"), (Stage.Late, null, "أسرة علي")], Texts(changes, Admin));
        Assert.Equal(told[2], Assert.Single(changes.Moved).Matter);
    }

    [Fact]
    public void What_is_solved_is_not_told_and_what_waits_again_is()
    {
        WaitingNow back = Record(LowStock, "أرز");
        (Matter solved, Matter again) = (Told(Record(LowStock, "سكر")), Told(back));
        again.Solve(Now.AddHours(-2));

        Changes changes = Comparison.Compare([solved, again], [new Answer([LowStock], [back], CatchUp: [LowStock])], [Person(Keeper)], Now);

        Assert.Equal([again], Assert.Single(changes.Sent).Matters.Select(l => l.Matter));
        Assert.Equal([solved], changes.Solved);
        Assert.Equal([again], changes.Reopened);
    }

    [Fact]
    public void A_kind_the_person_turned_off_and_a_kind_that_is_not_caught_up_stay_untold()
    {
        WaitingNow[] waiting = [Record(LowStock, "أرز"), Record(Return, "أسرة أحمد"), Record(14, "أسرة سعيد")];

        Changes changes = Comparison.Compare(
            [.. waiting.Select(Told)], [new Answer([LowStock], waiting[..1], CatchUp: [LowStock]), new Answer([Return, 14], waiting[1..], CatchUp: [Return])],
            [Person(Keeper)], Now, turnedOff: new HashSet<(Guid, int)> { (Keeper, LowStock) });

        Assert.Equal(Return, Assert.Single(changes.Sent).Kind);
    }

    [Theory]
    [InlineData("2026-12-30 10:00", "2026-12-30 23:59", "2026-12-31 08:00")]
    [InlineData("2026-12-30 06:00", "2026-12-30 07:59", "2026-12-30 08:00")]
    public void The_first_morning_after_the_opening_is_the_next_one(string opened, string stillEarly, string morning)
    {
        CheckState state = new(openForAll: false);
        state.Open(forAll: true, [LowStock, Return], At(opened), hour: 8);

        Assert.Empty(state.CatchUpDue(At(opened), hour: 8));
        Assert.Empty(state.CatchUpDue(At(stillEarly), hour: 8));
        Assert.Equal([LowStock, Return], state.CatchUpDue(At(morning), hour: 8));
    }

    [Fact]
    public void It_happens_once_and_a_kind_that_was_not_answered_has_it_at_the_next_check()
    {
        CheckState state = new(openForAll: false);
        state.Open(forAll: true, [LowStock, Return], At("2026-12-30 10:00"), hour: 8);

        state.Open(forAll: true, [LowStock, Return], At("2026-12-31 08:00"), hour: 8); // every check says the setting
        state.CaughtUp([LowStock]);
        Assert.Equal([Return], state.CatchUpDue(At("2026-12-31 08:15"), hour: 8));

        state.CaughtUp([Return]);
        state.Open(forAll: true, [LowStock, Return], At("2027-01-01 08:00"), hour: 8);
        Assert.Empty(state.CatchUpDue(At("2027-01-01 08:00"), hour: 8));
    }

    [Fact]
    public void A_center_that_starts_open_has_nothing_to_catch_up()
    {
        CheckState state = new(openForAll: true);
        state.Open(forAll: true, [LowStock], At("2026-12-30 10:00"), hour: 8);

        Assert.Empty(state.CatchUpDue(At("2026-12-31 09:00"), hour: 8));
    }

    [Fact]
    public void Closed_before_the_morning_it_waits_for_the_next_opening()
    {
        CheckState state = new(openForAll: false);
        state.Open(forAll: true, [LowStock], At("2026-12-30 10:00"), hour: 8);
        state.Open(forAll: false, [LowStock], At("2026-12-30 12:00"), hour: 8);
        Assert.Empty(state.CatchUpDue(At("2026-12-31 09:00"), hour: 8));

        state.Open(forAll: true, [LowStock], At("2027-01-05 10:00"), hour: 8);
        Assert.Empty(state.CatchUpDue(At("2027-01-05 11:00"), hour: 8));
        Assert.Equal([LowStock], state.CatchUpDue(At("2027-01-06 08:00"), hour: 8));
    }

    private static DateTime At(string local) => DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture);

    private static IEnumerable<(Stage, int?, string)> Texts(Changes changes, Guid employeeId) => changes.Sent.Where(n => n.EmployeeId == employeeId)
        .OrderBy(n => n.Stage)
        .Select(n => (n.Stage, n.Days, string.Join(' ', n.Matters.Select(l => l.Matter.NameAr).Order(StringComparer.Ordinal))));

    private static WaitingNow Record(int kind, string nameAr) => new(kind, Guid.NewGuid(), nameAr, new([Act]));

    private static Matter Told(WaitingNow record) => new(record, Now.AddDays(-3));

    private static Notification Has(Guid employeeId, params Matter[] matters) => new(employeeId, matters[0].Kind, matters, Now.AddDays(-3), matters[0].Stage);

    private static Receiver Person(Guid id) => new(id, new HashSet<string> { Act });
}
