using LogMyDay.Shared.DTOs;

namespace LogMyDay.App.Services.ColorSchemes;

/// <summary>
/// The rules of the colour scheme editor's entries: loading and saving them, switching a row between
/// Exact and Range, checking them before a save, and the Yes/No layout.
/// </summary>
public static class ColorSchemeEntries
{
    // Yes/No schemes are ordinary Exact 1 / Exact 0 entries underneath — the resolver reads a Boolean
    // tag's "true"/"false" as 1/0 — carrying "Yes"/"No" as their labels. Nothing else in the model
    // changes, so an old scheme built by hand from 1 and 0 reopens as Yes/No too.
    public const string YesLabel = "Yes";
    public const string NoLabel = "No";
    public const double YesValue = 1;
    public const double NoValue = 0;
    public const string YesDefaultColor = "#22c55e";
    public const string NoDefaultColor = "#ef4444";

    /// <summary>The editor's rows for a saved scheme. An entry whose two bounds are the same number is an
    /// Exact row; any other entry, open-ended ones included, is a Range row.</summary>
    public static List<ColorSchemeEntryRow> FromEntries(IEnumerable<ColorSchemeEntryResponse> entries)
    {
        return entries
            .OrderBy(e => e.SortOrder)
            .Select(entry =>
            {
                var isExact = entry.RangeFrom.HasValue && entry.RangeTo.HasValue && entry.RangeFrom == entry.RangeTo;

                return new ColorSchemeEntryRow
                {
                    IsRange = !isExact,
                    Value = isExact ? entry.RangeFrom : null,
                    From = entry.RangeFrom,
                    To = entry.RangeTo,
                    Color = entry.Color,
                    Label = entry.Label
                };
            })
            .ToList();
    }

    /// <summary>The entries to save, in the rows' order. An Exact row saves as a range from its value to
    /// itself. Labels are kept only for a Yes/No scheme.</summary>
    public static List<ColorSchemeEntryRequest> ToRequests(IReadOnlyList<ColorSchemeEntryRow> rows, bool isYesNo)
    {
        return rows.Select((row, index) => new ColorSchemeEntryRequest
        {
            RangeFrom = row.IsRange ? row.From : row.Value,
            RangeTo = row.IsRange ? row.To : row.Value,
            Color = row.Color,
            SortOrder = index,
            Label = isYesNo ? row.Label : null
        }).ToList();
    }

    /// <summary>
    /// Switches a row between Exact and Range, carrying the number across so changing your mind does not
    /// silently discard what you already typed: Exact → Range seeds both bounds with the value, Range →
    /// Exact takes the minimum, or the maximum when there is no minimum.
    /// </summary>
    public static void SetMode(ColorSchemeEntryRow row, bool isRange)
    {
        if (row.IsRange == isRange)
        {
            return;
        }

        if (isRange)
        {
            row.From = row.Value;
            row.To = row.Value;
        }
        else
        {
            row.Value = row.From ?? row.To;
        }

        row.IsRange = isRange;
    }

    /// <summary>
    /// The first problem that stops the rows from saving, or null. Without this an empty row saves as a
    /// pair of nulls, which the resolver reads as unbounded on both sides — an entry that silently
    /// swallows every value. A range with one bound is open-ended and fine. A Yes/No scheme's rows are
    /// fixed, so they are not checked.
    /// </summary>
    public static string? Validate(IReadOnlyList<ColorSchemeEntryRow> rows, bool isYesNo)
    {
        if (isYesNo)
        {
            return null;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var position = i + 1;

            if (!row.IsRange)
            {
                if (!row.Value.HasValue)
                {
                    return $"Entry {position}: enter the exact value it should match.";
                }

                continue;
            }

            if (!row.From.HasValue && !row.To.HasValue)
            {
                return $"Entry {position}: a range needs at least one bound — set a minimum, a maximum, or both.";
            }

            if (row.From.HasValue && row.To.HasValue && row.From > row.To)
            {
                return $"Entry {position}: the minimum ({row.From}) is above the maximum ({row.To}).";
            }
        }

        return null;
    }

    /// <summary>Exactly two exact entries, one for 1 and one for 0, in any order — a Yes/No scheme.</summary>
    public static bool LooksLikeYesNo(IReadOnlyList<ColorSchemeEntryRow> rows)
    {
        return rows.Count == 2
            && rows.All(r => !r.IsRange && r.Value.HasValue)
            && rows.Any(r => r.Value == YesValue)
            && rows.Any(r => r.Value == NoValue);
    }

    /// <summary>
    /// The fixed Yes and No pair that replaces the rows, keeping a colour already chosen for 1 or 0 so
    /// switching type doesn't throw away work.
    /// </summary>
    public static List<ColorSchemeEntryRow> YesNoRows(IReadOnlyList<ColorSchemeEntryRow> rows)
    {
        var yesColor = rows.FirstOrDefault(r => !r.IsRange && r.Value == YesValue)?.Color ?? YesDefaultColor;
        var noColor = rows.FirstOrDefault(r => !r.IsRange && r.Value == NoValue)?.Color ?? NoDefaultColor;

        return
        [
            new ColorSchemeEntryRow { Value = YesValue, Label = YesLabel, Color = yesColor },
            new ColorSchemeEntryRow { Value = NoValue, Label = NoLabel, Color = noColor }
        ];
    }
}
