using LogMyDay.UI.Components.Shared;

namespace LogMyDay.App.Tests;

// The todo form's start and due dates: a date alone saves, with the next full hour as its time.
public class DateAndTimeInputTests
{
    [Theory]
    [InlineData(6, 34, 7)]
    [InlineData(7, 0, 8)]
    [InlineData(0, 5, 1)]
    [InlineData(23, 15, 0)]
    public void NextFullHour_IsTheFullHourAfterNow(int hour, int minute, int expectedHour)
    {
        var now = new DateTime(2026, 12, 5, hour, minute, 0);

        Assert.Equal(new TimeOnly(expectedHour, 0), DateAndTimeInput.NextFullHour(now));
    }

    [Fact]
    public void ANewDate_StartsAtTheNextFullHour()
    {
        var now = new DateTime(2026, 12, 5, 6, 34, 0);

        Assert.Equal(new DateTime(2026, 12, 8, 7, 0, 0), DateAndTimeInput.WithDate(null, "2026-12-08", now));
    }

    [Fact]
    public void AChangedDate_KeepsItsTime()
    {
        var value = new DateTime(2026, 12, 8, 18, 30, 0);
        var now = new DateTime(2026, 12, 5, 6, 34, 0);

        Assert.Equal(new DateTime(2026, 12, 10, 18, 30, 0), DateAndTimeInput.WithDate(value, "2026-12-10", now));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void AnEmptiedDate_ClearsTheValue(string? date)
    {
        Assert.Null(DateAndTimeInput.WithDate(new DateTime(2026, 12, 8, 18, 30, 0), date, DateTime.Now));
    }

    [Fact]
    public void AChangedTime_KeepsTheDate()
    {
        var value = new DateTime(2026, 12, 8, 7, 0, 0);

        Assert.Equal(new DateTime(2026, 12, 8, 21, 45, 0), DateAndTimeInput.WithTime(value, "21:45"));
    }

    [Fact]
    public void AnEmptiedTime_KeepsTheValue()
    {
        var value = new DateTime(2026, 12, 8, 7, 0, 0);

        Assert.Equal(value, DateAndTimeInput.WithTime(value, ""));
        Assert.Null(DateAndTimeInput.WithTime(null, "21:45"));
    }
}
