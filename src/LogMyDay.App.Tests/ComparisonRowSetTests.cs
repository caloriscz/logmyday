using LogMyDay.App.Services.Insights;

namespace LogMyDay.App.Tests;

public class ComparisonRowSetTests
{
    private static IReadOnlyList<ComparisonRowConfig> Rows(int count)
    {
        // Each row carries its position as its tag, so a test can see which rows remain and in what order.
        return Enumerable.Range(0, count)
            .Select(i => i == 0 ? ComparisonRowConfig.Anchor(100) : ComparisonRowConfig.Comparison(100 + i))
            .ToList();
    }

    private static int?[] Tags(IReadOnlyList<ComparisonRowConfig> rows) => rows.Select(r => r.TagId).ToArray();

    // --- Add ---

    [Fact]
    public void Add_BelowMax_AppendsAnEmptyComparisonRow()
    {
        var rows = Rows(2);

        var result = ComparisonRowSet.Add(rows);

        Assert.Equal([100, 101, null], Tags(result));
        Assert.Equal(ComparisonRowConfig.Comparison(), result[^1]);
    }

    [Fact]
    public void Add_AtMax_IsANoOp()
    {
        var rows = Rows(ComparisonConstants.MaxRows);

        var result = ComparisonRowSet.Add(rows);

        Assert.Same(rows, result);
        Assert.False(ComparisonRowSet.CanAdd(rows));
    }

    [Fact]
    public void Add_LeavesTheInputUntouched()
    {
        var rows = Rows(2);

        var result = ComparisonRowSet.Add(rows);

        Assert.NotSame(rows, result);
        Assert.Equal([100, 101], Tags(rows));
    }

    // --- Remove ---

    [Fact]
    public void Remove_ReturnsANewListWithoutTheRow_AndLeavesTheInputUntouched()
    {
        var rows = Rows(4);

        var result = ComparisonRowSet.Remove(rows, 2);

        Assert.NotSame(rows, result);
        Assert.Equal([100, 101, 103], Tags(result));
        Assert.Equal([100, 101, 102, 103], Tags(rows));
    }

    [Fact]
    public void Remove_TheLastRow_Works()
    {
        var result = ComparisonRowSet.Remove(Rows(3), 2);

        Assert.Equal([100, 101], Tags(result));
    }

    [Fact]
    public void Remove_AtMinRows_IsANoOp()
    {
        var rows = Rows(ComparisonConstants.MinRows);

        var result = ComparisonRowSet.Remove(rows, 1);

        Assert.Same(rows, result);
        Assert.False(ComparisonRowSet.CanRemove(rows, 1));
    }

    [Fact]
    public void Remove_TheReferenceRow_IsANoOp()
    {
        var rows = Rows(4);

        var result = ComparisonRowSet.Remove(rows, 0);

        Assert.Same(rows, result);
        Assert.False(ComparisonRowSet.CanRemove(rows, 0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(99)]
    public void Remove_OutOfRange_IsANoOpRatherThanAThrow(int index)
    {
        var rows = Rows(4);

        var result = ComparisonRowSet.Remove(rows, index);

        Assert.Same(rows, result);
        Assert.False(ComparisonRowSet.CanRemove(rows, index));
    }

    [Fact]
    public void Remove_AQueuedSecondClickOnTheSameIndex_RemovesOnlyWhatIsStillThere()
    {
        // Two clicks on the last row's remove button: the second arrives after the first shortened the list.
        var once = ComparisonRowSet.Remove(Rows(3), 2);

        var twice = ComparisonRowSet.Remove(once, 2);

        Assert.Same(once, twice);
        Assert.Equal([100, 101], Tags(twice));
    }

    // --- Replace ---

    [Fact]
    public void Replace_ChangesOnlyThatRow_AndKeepsTheOrder()
    {
        var rows = Rows(4);
        var config = new ComparisonRowConfig(42, RowSyncMode.Offset, 7, ComparisonAggregation.Sum);

        var result = ComparisonRowSet.Replace(rows, 2, config);

        Assert.Equal([100, 101, 42, 103], Tags(result));
        Assert.Equal(config, result[2]);
        Assert.Equal(rows[0], result[0]);
        Assert.Equal(rows[1], result[1]);
        Assert.Equal(rows[3], result[3]);
    }

    [Fact]
    public void Replace_LeavesTheInputUntouched()
    {
        var rows = Rows(3);

        var result = ComparisonRowSet.Replace(rows, 1, ComparisonRowConfig.Comparison(42));

        Assert.NotSame(rows, result);
        Assert.Equal([100, 101, 102], Tags(rows));
    }

    [Fact]
    public void Replace_TheReferenceRow_IsAllowed()
    {
        var result = ComparisonRowSet.Replace(Rows(2), 0, ComparisonRowConfig.Anchor(42));

        Assert.Equal([42, 101], Tags(result));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void Replace_OutOfRange_IsANoOpRatherThanAThrow(int index)
    {
        var rows = Rows(3);

        var result = ComparisonRowSet.Replace(rows, index, ComparisonRowConfig.Comparison(42));

        Assert.Same(rows, result);
    }

    // --- CanRemove ---

    [Fact]
    public void CanRemove_AnyRowButTheReference_AboveMinRows()
    {
        var rows = Rows(3);

        Assert.Equal([false, true, true], Enumerable.Range(0, 3).Select(i => ComparisonRowSet.CanRemove(rows, i)));
    }
}
