using LogMyDay.App.Services.ColorSchemes;
using LogMyDay.Shared.DTOs;

namespace LogMyDay.App.Tests;

public class ColorSchemeEntriesTests
{
    private static ColorSchemeEntryRow Exact(double? value, string color = "#000000") => new() { Value = value, Color = color };

    private static ColorSchemeEntryRow Range(double? from, double? to, string color = "#000000") => new() { IsRange = true, From = from, To = to, Color = color };

    // --- Mode switch ---

    [Fact]
    public void SetMode_ExactToRange_SeedsBothBoundsWithTheValue()
    {
        var row = Exact(3);

        ColorSchemeEntries.SetMode(row, isRange: true);

        Assert.True(row.IsRange);
        Assert.Equal(3, row.From);
        Assert.Equal(3, row.To);
    }

    [Fact]
    public void SetMode_RangeToExact_TakesTheMinimum()
    {
        var row = Range(2, 5);

        ColorSchemeEntries.SetMode(row, isRange: false);

        Assert.False(row.IsRange);
        Assert.Equal(2, row.Value);
    }

    [Fact]
    public void SetMode_RangeToExact_TakesTheMaximum_WhenThereIsNoMinimum()
    {
        var row = Range(null, 5);

        ColorSchemeEntries.SetMode(row, isRange: false);

        Assert.Equal(5, row.Value);
    }

    [Fact]
    public void SetMode_ToTheSameMode_ChangesNothing()
    {
        var row = Range(2, 5);
        row.Value = 9;

        ColorSchemeEntries.SetMode(row, isRange: true);

        Assert.Equal((true, 9d, 2d, 5d), (row.IsRange, row.Value, row.From, row.To));
    }

    [Fact]
    public void SetMode_ThereAndBack_KeepsTheNumber()
    {
        var row = Exact(4);

        ColorSchemeEntries.SetMode(row, isRange: true);
        ColorSchemeEntries.SetMode(row, isRange: false);

        Assert.Equal(4, row.Value);
    }

    // --- Validation ---

    [Fact]
    public void Validate_ExactWithoutAValue_IsRejected()
    {
        var error = ColorSchemeEntries.Validate([Exact(1), Exact(null)], isYesNo: false);

        Assert.Equal("Entry 2: enter the exact value it should match.", error);
    }

    [Fact]
    public void Validate_RangeWithBothBoundsEmpty_IsRejected()
    {
        var error = ColorSchemeEntries.Validate([Range(null, null)], isYesNo: false);

        Assert.Equal("Entry 1: a range needs at least one bound — set a minimum, a maximum, or both.", error);
    }

    [Fact]
    public void Validate_RangeWithMinAboveMax_IsRejected()
    {
        var error = ColorSchemeEntries.Validate([Range(5, 2)], isYesNo: false);

        Assert.Equal("Entry 1: the minimum (5) is above the maximum (2).", error);
    }

    [Theory]
    [InlineData(1.0, null)]
    [InlineData(null, 5.0)]
    public void Validate_RangeWithExactlyOneBound_IsAccepted(double? from, double? to)
    {
        Assert.Null(ColorSchemeEntries.Validate([Range(from, to)], isYesNo: false));
    }

    [Fact]
    public void Validate_RangeWithEqualBounds_AndExactValues_AreAccepted()
    {
        Assert.Null(ColorSchemeEntries.Validate([Range(3, 3), Exact(0), Exact(1)], isYesNo: false));
    }

    [Fact]
    public void Validate_NoRows_IsAccepted()
    {
        Assert.Null(ColorSchemeEntries.Validate([], isYesNo: false));
    }

    [Fact]
    public void Validate_AYesNoScheme_IsNotChecked()
    {
        Assert.Null(ColorSchemeEntries.Validate([Exact(null)], isYesNo: true));
    }

    // --- Loading and saving ---

    [Fact]
    public void FromEntries_EqualBoundsAreExact_OthersAreRanges_InSortOrder()
    {
        var rows = ColorSchemeEntries.FromEntries(
        [
            new ColorSchemeEntryResponse { RangeFrom = 4, RangeTo = null, Color = "#c", SortOrder = 2 },
            new ColorSchemeEntryResponse { RangeFrom = 1, RangeTo = 1, Color = "#a", SortOrder = 0, Label = "One" },
            new ColorSchemeEntryResponse { RangeFrom = 2, RangeTo = 3, Color = "#b", SortOrder = 1 }
        ]);

        Assert.Equal(["#a", "#b", "#c"], rows.Select(r => r.Color));
        Assert.Equal((false, 1d, "One"), (rows[0].IsRange, rows[0].Value, rows[0].Label));
        Assert.Equal((true, 2d, 3d), (rows[1].IsRange, rows[1].From, rows[1].To));
        Assert.Equal((true, 4d, (double?)null), (rows[2].IsRange, rows[2].From, rows[2].To));
    }

    [Fact]
    public void ToRequests_ExactSavesAsARangeFromTheValueToItself_InRowOrder()
    {
        var requests = ColorSchemeEntries.ToRequests([Range(null, 5, "#a"), Exact(7, "#b")], isYesNo: false);

        Assert.Equal((null, 5d, "#a", 0), (requests[0].RangeFrom, requests[0].RangeTo, requests[0].Color, requests[0].SortOrder));
        Assert.Equal((7d, 7d, "#b", 1), (requests[1].RangeFrom, requests[1].RangeTo, requests[1].Color, requests[1].SortOrder));
    }

    [Fact]
    public void ToRequests_KeepsLabelsOnlyForAYesNoScheme()
    {
        var rows = ColorSchemeEntries.YesNoRows([]);

        Assert.Equal(["Yes", "No"], ColorSchemeEntries.ToRequests(rows, isYesNo: true).Select(r => r.Label));
        Assert.All(ColorSchemeEntries.ToRequests(rows, isYesNo: false), r => Assert.Null(r.Label));
    }

    [Fact]
    public void SaveThenLoad_GivesTheSameRows()
    {
        var rows = new List<ColorSchemeEntryRow> { Exact(1, "#a"), Range(2, 4, "#b"), Range(null, 0, "#c") };

        var reloaded = ColorSchemeEntries.FromEntries(ColorSchemeEntries.ToRequests(rows, isYesNo: false)
            .Select(r => new ColorSchemeEntryResponse { RangeFrom = r.RangeFrom, RangeTo = r.RangeTo, Color = r.Color, SortOrder = r.SortOrder, Label = r.Label }));

        Assert.Equal(
            rows.Select(r => (r.IsRange, r.IsRange ? null : r.Value, r.IsRange ? r.From : null, r.IsRange ? r.To : null, r.Color)),
            reloaded.Select(r => (r.IsRange, r.IsRange ? null : r.Value, r.IsRange ? r.From : null, r.IsRange ? r.To : null, r.Color)));
    }

    // --- Yes/No ---

    [Fact]
    public void LooksLikeYesNo_TwoExactRowsForOneAndZero_InAnyOrder()
    {
        Assert.True(ColorSchemeEntries.LooksLikeYesNo([Exact(0), Exact(1)]));
        Assert.False(ColorSchemeEntries.LooksLikeYesNo([Exact(1), Exact(2)]));
        Assert.False(ColorSchemeEntries.LooksLikeYesNo([Exact(1), Range(0, 0)]));
        Assert.False(ColorSchemeEntries.LooksLikeYesNo([Exact(1), Exact(0), Exact(2)]));
    }

    [Fact]
    public void YesNoRows_KeepAColourAlreadyChosenForOneOrZero()
    {
        var rows = ColorSchemeEntries.YesNoRows([Exact(0, "#123456"), Range(1, 1, "#abcdef")]);

        Assert.Equal((1d, "Yes", ColorSchemeEntries.YesDefaultColor), (rows[0].Value, rows[0].Label, rows[0].Color));
        Assert.Equal((0d, "No", "#123456"), (rows[1].Value, rows[1].Label, rows[1].Color));
    }
}
