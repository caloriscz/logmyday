namespace LogMyDay.UI.Services;

/// <summary>The times a reminder or todo completed through its record form sends, for the day the
/// page shows. The server stores the record in the user's time zone and refuses a completion whose
/// DoneAt falls on another of the user's days, so both come from one clock: today the current
/// instant, another day its noon. Mixing clocks (the app's date for DoneAt, the instant for the
/// record) split them around midnight when the app runs in another time zone than the user, such
/// as a web server in UTC. "Today" is the user's, in the zone given; without one, the app's.</summary>
public static class RecordCompletionTime
{
    /// <summary>The record form's default time, on the app's clock (the mobile app, which runs in the
    /// user's zone): today the current instant, sent with the app's offset.</summary>
    public static DateTime RecordTime(DateTime day)
    {
        return day.Date == DateTime.Today ? DateTime.Now : day.Date.AddHours(12);
    }

    /// <summary>The record form's default time, for a user in that time zone (the web app): today the
    /// user's wall-clock time now, Unspecified, which the form shows and the API keeps as the user's
    /// time. The server's clock would show, look up and, once edited, store another day around
    /// midnight.</summary>
    public static DateTime RecordTime(DateTime day, TimeZoneInfo zone)
    {
        return day.Date == UserClock.Today(zone)
            ? DateTime.SpecifyKind(UserClock.Now(zone), DateTimeKind.Unspecified)
            : day.Date.AddHours(12);
    }

    /// <summary>The completion's DoneAt, in UTC, for a record saved from that form.</summary>
    public static DateTime DoneAt(DateTime day) => DoneAt(day, TimeZoneInfo.Local);

    /// <summary>The completion's DoneAt, in UTC, for a user in that time zone.</summary>
    public static DateTime DoneAt(DateTime day, TimeZoneInfo zone)
    {
        return day.Date == UserClock.Today(zone) ? DateTime.UtcNow : UserClock.NoonUtc(day, zone);
    }
}
