namespace Notifications.Domain.Tests;

/// <summary>A kind that tells of something that happened (association_docs#297): always one each, in its own words, and never of what
/// happened before the kind was live.</summary>
public sealed class InformingTests
{
    private const int OrderReceived = 16;
    private const int InPart = 1;

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Receiver Maker = new(Guid.NewGuid(), new HashSet<string>());

    [Fact]
    public void Two_records_in_one_check_are_two_notifications_each_with_its_text()
    {
        (WaitingNow full, WaitingNow part) = (Receipt("PO-1"), Receipt("PO-2") with { Text = InPart });

        Changes changes = Comparison.Compare([], [new Answer([OrderReceived], [full, part])], [Maker], Now, oneEach: [OrderReceived]);

        Assert.Equal([("PO-1", 0), ("PO-2", InPart)], changes.Sent.Select(n => (Assert.Single(n.Matters).Matter.NameAr, n.Text)));
    }

    [Fact]
    public void A_record_keeps_what_it_opens()
    {
        WaitingNow receipt = Receipt("PO-1") with { OpensId = Guid.NewGuid() };

        Changes changes = Comparison.Compare([], [new Answer([OrderReceived], [receipt])], [Maker], Now);

        Assert.Equal((receipt.RecordId, receipt.OpensId), (changes.Opened[0].RecordId, changes.Opened[0].OpensId));
    }

    [Fact]
    public void What_the_first_answer_holds_is_kept_and_nobody_is_told_of_it()
    {
        WaitingNow old = Receipt("PO-1");

        Changes first = Comparison.Compare([], [new Answer([OrderReceived], [old], History: [OrderReceived])], [Maker], Now);

        Assert.Equal(old.RecordId, Assert.Single(first.Opened).RecordId);
        Assert.Empty(first.Sent);

        Changes next = Comparison.Compare(first.Opened, [new Answer([OrderReceived], [old, Receipt("PO-2")])], [Maker], Now.AddMinutes(1));
        Assert.Equal("PO-2", Assert.Single(Assert.Single(next.Sent).Matters).Matter.NameAr);
    }

    private static WaitingNow Receipt(string nameAr) => new(OrderReceived, Guid.NewGuid(), nameAr, new([]) { OnlyEmployeeId = Maker.EmployeeId });
}
