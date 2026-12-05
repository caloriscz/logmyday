using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

// The web app's server runs in UTC here; the user is ahead of it or behind it around midnight.
public class UserClockTests
{
    private static readonly TimeZoneInfo Server = TimeZoneInfo.Utc;
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    [Fact]
    public void UserAheadOfTheServer_AfterTheUsersMidnight_TodayIsTheUsersNextDay()
    {
        // 00:30 in Prague, 23:30 the day before on the server.
        var utcNow = new DateTime(2026, 12, 5, 23, 30, 0, DateTimeKind.Utc);

        Assert.Equal(new DateTime(2026, 12, 5), UserClock.Today(Server, utcNow));
        Assert.Equal(new DateTime(2026, 12, 6), UserClock.Today(Prague, utcNow));
        Assert.Equal(new DateTime(2026, 12, 6, 0, 30, 0), UserClock.Now(Prague, utcNow));
        Assert.Equal(new DateTime(2026, 12, 6, 11, 0, 0, DateTimeKind.Utc), UserClock.NoonUtc(UserClock.Today(Prague, utcNow), Prague));
    }

    [Fact]
    public void UserBehindTheServer_AfterTheServersMidnight_TodayIsTheUsersPreviousDay()
    {
        // 21:30 in New York, 02:30 the next day on the server.
        var utcNow = new DateTime(2026, 12, 6, 2, 30, 0, DateTimeKind.Utc);

        Assert.Equal(new DateTime(2026, 12, 6), UserClock.Today(Server, utcNow));
        Assert.Equal(new DateTime(2026, 12, 5), UserClock.Today(NewYork, utcNow));
        Assert.Equal(new DateTime(2026, 12, 5, 21, 30, 0), UserClock.Now(NewYork, utcNow));
        Assert.Equal(new DateTime(2026, 12, 5, 17, 0, 0, DateTimeKind.Utc), UserClock.NoonUtc(UserClock.Today(NewYork, utcNow), NewYork));
    }

    // Noon of the server's zone falls on another of the user's days for a user far enough away;
    // noon of the user's zone always stays on the user's day.
    [Theory]
    [InlineData("Pacific/Kiritimati")]
    [InlineData("Etc/GMT+12")]
    [InlineData("Europe/Prague")]
    [InlineData("America/New_York")]
    public void NoonUtc_FallsOnTheSameDayOfTheUsers(string zoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var day = new DateTime(2026, 12, 6);

        var noonUtc = UserClock.NoonUtc(day, zone);

        Assert.Equal(DateTimeKind.Utc, noonUtc.Kind);
        Assert.Equal(day.AddHours(12), TimeZoneInfo.ConvertTimeFromUtc(noonUtc, zone));
    }

    [Fact]
    public void RecordCompletionTime_InTheUsersZone_TodayIsTheUsersAndAnotherDayItsNoon()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati");
        var before = DateTime.UtcNow;
        var today = UserClock.Today(zone);
        var record = RecordCompletionTime.RecordTime(today, zone);
        var doneAt = RecordCompletionTime.DoneAt(today, zone);
        var after = DateTime.UtcNow;

        // The record is the user's wall-clock time now, which the form shows and the API keeps as is.
        Assert.Equal(DateTimeKind.Unspecified, record.Kind);
        Assert.Equal(today, record.Date);
        Assert.InRange(TimeZoneInfo.ConvertTimeToUtc(record, zone), before, after);
        Assert.InRange(doneAt, before, after);

        var anotherDay = today.AddDays(-3);

        Assert.Equal(anotherDay.AddHours(12), RecordCompletionTime.RecordTime(anotherDay, zone));
        Assert.Equal(UserClock.NoonUtc(anotherDay, zone), RecordCompletionTime.DoneAt(anotherDay, zone));
    }
}
