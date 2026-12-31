namespace Notifications.Domain.Tests;

/// <summary>When a push that was not taken is tried again: after 1, 5, 15 and 60 minutes, or when the push server says, and never from the
/// evening on (association_docs#306).</summary>
public sealed class PushTriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Evening = new(2026, 12, 30, 20, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    public void It_is_tried_again_after_1_5_15_and_60_minutes(int tries, int minutes) =>
        Assert.Equal(Now.AddMinutes(minutes), Push.TryAgainAt(tries, Now, null, Evening));

    [Fact]
    public void After_five_tries_it_is_given_up_whatever_the_server_says()
    {
        Assert.Null(Push.TryAgainAt(5, Now, null, Evening));
        Assert.Null(Push.TryAgainAt(5, Now, Now.AddMinutes(2), Evening));
    }

    [Fact]
    public void When_the_server_says_when_it_is_then()
    {
        Assert.Equal(Now.AddSeconds(10), Push.TryAgainAt(1, Now, Now.AddSeconds(10), Evening));
        Assert.Equal(Now.AddHours(3), Push.TryAgainAt(2, Now, Now.AddHours(3), Evening));
    }

    [Fact]
    public void A_time_that_is_over_says_nothing() =>
        Assert.Equal(Now.AddMinutes(1), Push.TryAgainAt(1, Now, Now, Evening));

    [Fact]
    public void Never_from_the_evening_on()
    {
        Assert.Equal(Evening.AddSeconds(-1), Push.TryAgainAt(1, Evening.AddSeconds(-61), null, Evening));
        Assert.Null(Push.TryAgainAt(1, Evening.AddSeconds(-60), null, Evening));
        Assert.Null(Push.TryAgainAt(1, Now, Evening, Evening));
    }
}
