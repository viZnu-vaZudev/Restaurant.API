using System.Globalization;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.MenuManagement;

namespace Restaurant.Api.Tests;

public sealed class MenuScheduleTests
{
    [Theory]
    [InlineData("2026-12-05T16:29:59Z", false)]
    [InlineData("2026-12-05T16:30:00Z", true)]
    [InlineData("2026-12-05T18:30:00Z", true)]
    [InlineData("2026-12-05T20:30:00Z", false)]
    public void Overnight_window_wraps_week_at_branch_local_midnight(string utc, bool available)
    {
        MenuWindow[] windows = [new(6, "22:00", "02:00")];
        var instant = DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

        MenuSchedule.Validate(windows);
        Assert.Equal(available, MenuSchedule.IsAvailable(windows, MenuSchedule.Zone("Asia/Kolkata"), instant));
    }

    [Theory]
    [InlineData("2026-11-01T05:15:00Z")]
    [InlineData("2026-11-01T06:15:00Z")]
    public void Both_occurrences_of_a_repeated_local_time_are_available(string utc)
    {
        MenuWindow[] windows = [new(0, "01:00", "01:30")];
        var instant = DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

        Assert.True(MenuSchedule.IsAvailable(windows, MenuSchedule.Zone("America/New_York"), instant));
    }

    [Fact]
    public void Inherited_empty_and_intersecting_schedules_are_distinct()
    {
        var zone = MenuSchedule.Zone("Asia/Kolkata");

        Assert.True(MenuSchedule.IsAvailable(null, zone, DateTimeOffset.UnixEpoch));
        Assert.False(MenuSchedule.IsAvailable([], zone, DateTimeOffset.UnixEpoch));
        Assert.Throws<SaasProblem>(() => MenuSchedule.Validate([new(6, "22:00", "02:00"), new(0, "01:00", "03:00")]));
        MenuSchedule.Validate([new(6, "22:00", "02:00"), new(0, "02:00", "03:00"), new(1, "00:00", "24:00")]);
    }
}
