using System.Globalization;
using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

public class GoToDayOptionTests
{
    [Fact]
    public void AFormOnAnotherDay_IsOffered()
    {
        Assert.True(GoToDayOption.IsOffered(new DateTime(2026, 12, 5), new DateTime(2026, 12, 7, 8, 30, 0)));
    }

    [Fact]
    public void AFormOnThePagesDay_IsNotOffered_WhateverTheTime()
    {
        Assert.False(GoToDayOption.IsOffered(new DateTime(2026, 12, 5), new DateTime(2026, 12, 5, 23, 59, 0)));
        Assert.False(GoToDayOption.IsOffered(new DateTime(2026, 12, 5, 14, 0, 0), new DateTime(2026, 12, 5)));
    }

    [Fact]
    public void APageThatShowsNoDay_OffersNothing()
    {
        Assert.False(GoToDayOption.IsOffered(null, new DateTime(2026, 12, 7)));
    }

    [Fact]
    public void TheLabel_NamesTheDayInTheUsersCulture()
    {
        var day = new DateTime(2026, 12, 7, 8, 30, 0);

        Assert.Equal("Go to Monday, December 7, 2026 after saving", GoToDayOption.Label(day, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal($"Go to {day.ToString("D", CultureInfo.GetCultureInfo("cs-CZ"))} after saving", GoToDayOption.Label(day, CultureInfo.GetCultureInfo("cs-CZ")));
    }
}
