using System.Globalization;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Modules.Saas.MenuManagement;

public static class MenuSchedule
{
    private const int MinutesPerDay = 24 * 60;
    private const int MinutesPerWeek = 7 * MinutesPerDay;

    public static void Validate(MenuWindow[]? windows)
    {
        if (windows is null)
        {
            return;
        }

        if (windows.Length > 50)
        {
            throw Invalid("At most 50 availability windows are allowed.");
        }

        var end = -1;
        foreach (var range in windows.SelectMany(Ranges).OrderBy(range => range.Start))
        {
            if (range.Start < end)
            {
                throw Invalid("Availability windows overlap.");
            }

            end = range.End;
        }
    }

    public static bool IsAvailable(MenuWindow[]? windows, TimeZoneInfo zone, DateTimeOffset instant)
    {
        if (windows is null)
        {
            return true;
        }

        var local = TimeZoneInfo.ConvertTime(instant, zone);
        var minute = (int)local.DayOfWeek * MinutesPerDay + local.Hour * 60 + local.Minute;
        return windows.SelectMany(Ranges).Any(range => range.Start <= minute && minute < range.End);
    }

    public static TimeZoneInfo Zone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100 ||
            !TimeZoneInfo.TryConvertIanaIdToWindowsId(value, out _) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(value, out var zone))
        {
            throw Invalid("Use an IANA time zone such as Asia/Kolkata.");
        }

        return zone;
    }

    private static IEnumerable<(int Start, int End)> Ranges(MenuWindow window)
    {
        if (window is null || window.DayOfWeek is < 0 or > 6 ||
            !TimeOnly.TryParseExact(window.Start, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var start))
        {
            throw Invalid("Use a valid weekday and start time in HH:mm format.");
        }

        var firstMinute = start.Hour * 60 + start.Minute;
        int lastMinute;
        if (window.End == "24:00")
        {
            lastMinute = MinutesPerDay;
        }
        else if (TimeOnly.TryParseExact(window.End, "HH:mm", CultureInfo.InvariantCulture,
                     DateTimeStyles.None, out var end))
        {
            lastMinute = end.Hour * 60 + end.Minute;
        }
        else
        {
            throw Invalid("Use a valid end time in HH:mm format.");
        }

        if (firstMinute == lastMinute)
        {
            throw Invalid("Availability windows must have different start and end times.");
        }

        var offset = window.DayOfWeek * MinutesPerDay;
        var absoluteEnd = offset + lastMinute + (lastMinute < firstMinute ? MinutesPerDay : 0);
        yield return (offset + firstMinute, Math.Min(absoluteEnd, MinutesPerWeek));
        if (absoluteEnd > MinutesPerWeek)
        {
            yield return (0, absoluteEnd - MinutesPerWeek);
        }
    }

    private static SaasProblem Invalid(string detail) => new(400, "Invalid menu availability", detail);
}
