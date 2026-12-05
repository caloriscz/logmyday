namespace LogMyDay.UI.Services;

/// <summary>The user's clock and calendar day, in the user's time zone. The web app runs on a server
/// whose time zone can differ from the user's (a server or container in UTC, a user in Prague), so
/// its DateTime.Today and DateTime.Now are the server's and, near midnight, fall on another day than
/// the user's. The mobile app runs in the user's zone and passes TimeZoneInfo.Local.</summary>
public static class UserClock
{
    /// <summary>The user's wall-clock time now.</summary>
    public static DateTime Now(TimeZoneInfo zone) => Now(zone, DateTime.UtcNow);

    /// <summary>The user's wall-clock time at the given UTC instant.</summary>
    public static DateTime Now(TimeZoneInfo zone, DateTime utcNow) => TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);

    /// <summary>The user's calendar day now.</summary>
    public static DateTime Today(TimeZoneInfo zone) => Today(zone, DateTime.UtcNow);

    /// <summary>The user's calendar day at the given UTC instant.</summary>
    public static DateTime Today(TimeZoneInfo zone, DateTime utcNow) => Now(zone, utcNow).Date;

    /// <summary>Noon of the day in the user's time zone, in UTC: the instant a completion for that day
    /// sends, so that it counts for that day of the user's.</summary>
    public static DateTime NoonUtc(DateTime day, TimeZoneInfo zone)
    {
        var noon = DateTime.SpecifyKind(day.Date.AddHours(12), DateTimeKind.Unspecified);

        return TimeZoneInfo.ConvertTimeToUtc(noon, zone);
    }
}
