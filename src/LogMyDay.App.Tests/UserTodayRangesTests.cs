using LogMyDay.App.Models;
using LogMyDay.App.Services.Charts;
using LogMyDay.Domain.Constants;
using LogMyDay.Shared.Enums;
using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

// Reports and Charts end their date ranges on the user's today. At 00:30 in Prague the server in UTC
// is still on the previous day.
public class UserTodayRangesTests
{
    private static readonly DateTime UtcNow = new(2026, 12, 5, 23, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime UsersToday = UserClock.Today(TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"), UtcNow);

    [Fact]
    public void ReportPageState_SetToday_EndsTheDefaultRangesAndThePresetsOnTheUsersDay()
    {
        var state = new ReportPageState();

        state.SetToday(UsersToday);

        Assert.Equal(new DateTime(2026, 12, 6), state.Today);
        Assert.Equal(new DateTime(2026, 12, 6), state.ExcelEndDate);
        Assert.Equal(new DateTime(2026, 11, 6), state.ExcelStartDate);
        Assert.Equal(new DateTime(2026, 12, 6), state.HtmlEndDate);
        Assert.Equal(new DateTime(2026, 11, 6), state.HtmlStartDate);

        var (start, end, _) = state.CalculateDateRange(ReportDatePreset.LastQuarter);

        Assert.Equal(new DateTime(2026, 9, 6), start);
        Assert.Equal(new DateTime(2026, 12, 6), end);
    }

    [Fact]
    public void ChartDataService_ApplyDateFilter_LastMonthEndsOnTheUsersDay()
    {
        var service = new ChartDataService(null!);
        var data = new List<ChartDataPoint>
        {
            new(1, new DateTime(2026, 11, 5)),
            new(2, new DateTime(2026, 11, 6)),
            // Logged on the user's today, which is still tomorrow on the server.
            new(3, new DateTime(2026, 12, 6)),
        };

        var filtered = service.ApplyDateFilter(data, ChartConstants.DateRangeLastMonth, UsersToday);

        Assert.Equal([2m, 3m], filtered.Select(p => p.Value));
    }
}
