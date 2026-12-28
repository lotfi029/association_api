using BuildingBlocks;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Domain.Tests;

/// <summary>An exception of one person (association_docs#180): its reason and author, and the last day it works.</summary>
public sealed class UserPermissionOverrideTests
{
    private const string Permission = "HR.Departments.View";
    private static readonly DateTimeOffset _now = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly _lastDay = new(2026, 12, 31);

    /// <summary>23:59:59 of the last day in Cairo, as the web sends it.</summary>
    private static readonly DateTimeOffset _endOfLastDay = StartOf(_lastDay.AddDays(1)).AddSeconds(-1);

    [Fact]
    public void Ending_at_the_last_second_of_a_Cairo_day_it_works_that_day_and_not_the_next()
    {
        UserPermissionOverride exception = Grant(_endOfLastDay);

        Assert.False(exception.IsExpired(StartOf(_lastDay)));
        Assert.False(exception.IsExpired(_endOfLastDay));
        Assert.True(exception.IsExpired(StartOf(_lastDay.AddDays(1))));
    }

    [Fact]
    public void Without_a_last_day_it_never_ends() => Assert.False(Grant(null).IsExpired(_now.AddYears(50)));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_reason_is_required(string reason)
    {
        var author = Guid.NewGuid();

        Assert.Equal(PermissionErrors.ReasonRequired, UserPermissionOverride.Grant(Guid.NewGuid(), Permission, author, reason, _now).Error);
        Assert.Equal(PermissionErrors.ReasonRequired, UserPermissionOverride.Deny(Guid.NewGuid(), Permission, author, reason, _now).Error);
        Assert.Equal(PermissionErrors.ReasonRequired, Grant(null).ChangeGrant(false, reason, author, null, _now).Error);
    }

    [Fact]
    public void Changing_it_replaces_the_reason_the_author_and_the_end()
    {
        UserPermissionOverride exception = Grant(null);
        var second = Guid.NewGuid();

        Assert.True(exception.ChangeGrant(false, "second", second, _endOfLastDay, _now).IsSuccess);

        Assert.False(exception.IsGranted);
        Assert.Equal("second", exception.Reason);
        Assert.Equal(second, exception.GrantedById);
        Assert.Equal(_endOfLastDay, exception.ExpiresAt);
    }

    private static DateTimeOffset StartOf(DateOnly day) => new(OrganizationCalendar.LocalDayStartUtc(day));

    private static UserPermissionOverride Grant(DateTimeOffset? expiresAt) =>
        UserPermissionOverride.Grant(Guid.NewGuid(), Permission, Guid.NewGuid(), "first", _now, expiresAt).Value!;
}
