using Hr.Domain.Identity;

namespace Hr.Domain.Tests;

/// <summary>When a replaced refresh token may be presented again (the browser never received the answer).</summary>
public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset _revokedAt = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _window = TimeSpan.FromSeconds(30);

    [Fact]
    public void A_replaced_token_can_be_retried_inside_the_window() =>
        Assert.True(Replaced().CanBeRetried(_revokedAt.AddSeconds(5), _window));

    [Fact]
    public void A_replaced_token_can_be_retried_at_exactly_30_seconds() =>
        Assert.True(Replaced().CanBeRetried(_revokedAt.AddSeconds(30), _window));

    [Fact]
    public void A_replaced_token_cannot_be_retried_just_over_30_seconds() =>
        Assert.False(Replaced().CanBeRetried(_revokedAt.AddSeconds(30).AddTicks(1), _window));

    [Fact]
    public void A_token_that_is_not_revoked_is_not_a_retry() =>
        Assert.False(New().CanBeRetried(_revokedAt, _window));

    [Fact]
    public void A_token_revoked_with_no_replacement_cannot_be_retried()
    {
        RefreshToken token = New();
        token.Revoke(_revokedAt);

        Assert.False(token.CanBeRetried(_revokedAt.AddSeconds(5), _window));
    }

    [Fact]
    public void A_window_of_zero_is_always_off() =>
        Assert.False(Replaced().CanBeRetried(_revokedAt, TimeSpan.Zero));

    private static RefreshToken Replaced()
    {
        RefreshToken token = New();
        token.Revoke(_revokedAt, Guid.CreateVersion7());
        return token;
    }

    private static RefreshToken New() => RefreshToken.Issue(
        Guid.CreateVersion7(), "hash", _revokedAt.AddMinutes(30), "stamp", Guid.CreateVersion7(), _revokedAt.AddMinutes(-15)).Value!;
}
