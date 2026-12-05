namespace LogMyDay.App.Services.Insights;

/// <summary>
/// The rules for adding, removing and changing the rows of the timeline comparison. Each operation
/// returns a new list and never changes the one it was given, so a page that swaps its rows wholesale
/// never shows a half-updated set: a render that happens while the data reloads sees either the old
/// rows or the new ones. An operation that isn't allowed returns the input itself.
/// </summary>
public static class ComparisonRowSet
{
    public static bool CanAdd(IReadOnlyList<ComparisonRowConfig> rows) => rows.Count < ComparisonConstants.MaxRows;

    /// <summary>Row 0 is the reference row and stays; the others go while more than the minimum remain.</summary>
    public static bool CanRemove(IReadOnlyList<ComparisonRowConfig> rows, int index)
        => index > 0 && index < rows.Count && rows.Count > ComparisonConstants.MinRows;

    /// <summary>Adds an empty comparison row at the end.</summary>
    public static IReadOnlyList<ComparisonRowConfig> Add(IReadOnlyList<ComparisonRowConfig> rows)
    {
        if (!CanAdd(rows))
        {
            return rows;
        }

        return [.. rows, ComparisonRowConfig.Comparison()];
    }

    public static IReadOnlyList<ComparisonRowConfig> Remove(IReadOnlyList<ComparisonRowConfig> rows, int index)
    {
        if (!CanRemove(rows, index))
        {
            return rows;
        }

        return [.. rows.Take(index), .. rows.Skip(index + 1)];
    }

    public static IReadOnlyList<ComparisonRowConfig> Replace(IReadOnlyList<ComparisonRowConfig> rows, int index, ComparisonRowConfig config)
    {
        if (index < 0 || index >= rows.Count)
        {
            return rows;
        }

        return [.. rows.Take(index), config, .. rows.Skip(index + 1)];
    }
}
