using LogMyDay.Shared.DTOs;
using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

public class TodoFilterTests
{
    private static readonly DateTime Today = new(2026, 12, 5);

    private static TodoItemResponse Item(string title = "Item", string? notes = null, DateTime? start = null, DateTime? due = null)
        => new() { Title = title, Notes = notes, StartDate = start, DueDate = due };

    [Fact]
    public void Default_ShowsWhatThePageShowedBefore_StartedItemsOnly()
    {
        var filter = TodoFilter.Default;

        Assert.False(filter.IsActive);
        Assert.True(filter.Matches(Item(), Today));
        Assert.True(filter.Matches(Item(start: Today.AddHours(18)), Today));
        Assert.True(filter.Matches(Item(start: Today.AddDays(-3)), Today));
        Assert.False(filter.Matches(Item(start: Today.AddDays(1)), Today));
    }

    [Fact]
    public void NotStarted_ShowsOnlyItemsStartingAfterToday()
    {
        var filter = new TodoFilter(Start: TodoStartFilter.NotStarted);

        Assert.True(filter.IsActive);
        Assert.True(filter.Matches(Item(start: Today.AddDays(1)), Today));
        Assert.False(filter.Matches(Item(start: Today.AddHours(9)), Today));
        Assert.False(filter.Matches(Item(), Today));
    }

    [Fact]
    public void AllOpen_ShowsStartedAndNotStarted()
    {
        var filter = new TodoFilter(Start: TodoStartFilter.AllOpen);

        Assert.True(filter.Matches(Item(), Today));
        Assert.True(filter.Matches(Item(start: Today.AddDays(30)), Today));
    }

    [Theory]
    [InlineData(TodoDueFilter.Overdue, -1, true)]
    [InlineData(TodoDueFilter.Overdue, 0, false)]
    [InlineData(TodoDueFilter.Today, 0, true)]
    [InlineData(TodoDueFilter.Today, 1, false)]
    [InlineData(TodoDueFilter.Next7Days, 0, true)]
    [InlineData(TodoDueFilter.Next7Days, 6, true)]
    [InlineData(TodoDueFilter.Next7Days, 7, false)]
    [InlineData(TodoDueFilter.Next7Days, -1, false)]
    [InlineData(TodoDueFilter.NoDueDate, 0, false)]
    [InlineData(TodoDueFilter.Any, -10, true)]
    public void Due_ComparesCalendarDays(TodoDueFilter due, int dueInDays, bool expected)
    {
        // A due time later in the day still counts for that day.
        var filter = new TodoFilter(Due: due);

        Assert.Equal(expected, filter.Matches(Item(due: Today.AddDays(dueInDays).AddHours(17)), Today));
    }

    [Fact]
    public void NoDueDate_ShowsItemsWithoutOne()
    {
        var filter = new TodoFilter(Due: TodoDueFilter.NoDueDate);

        Assert.True(filter.Matches(Item(), Today));
        Assert.False(filter.Matches(Item(due: Today), Today));
        Assert.False(new TodoFilter(Due: TodoDueFilter.Overdue).Matches(Item(), Today));
    }

    [Fact]
    public void Search_FindsTitleOrNotes_IgnoringCaseAndAccents()
    {
        var filter = TodoFilter.Create("  lek ", TodoStartFilter.Started, TodoDueFilter.Any);

        Assert.Equal("lek", filter.Search);
        Assert.True(filter.Matches(Item(title: "Vyzvednout LÉKY"), Today));
        Assert.True(filter.Matches(Item(title: "Pharmacy", notes: "recept na lék"), Today));
        Assert.False(filter.Matches(Item(title: "Pharmacy", notes: "prescription"), Today));
    }

    [Fact]
    public void Search_AppliesWithTheStartAndDueFilters()
    {
        var filter = new TodoFilter("call", TodoStartFilter.Started, TodoDueFilter.Today);

        Assert.True(filter.Matches(Item(title: "Call the bank", due: Today), Today));
        Assert.False(filter.Matches(Item(title: "Call the bank", due: Today.AddDays(1)), Today));
        Assert.False(filter.Matches(Item(title: "Call the bank", start: Today.AddDays(1), due: Today), Today));
    }

    [Fact]
    public void Create_EmptySearchIsNone_AndALongOneIsCut()
    {
        Assert.Null(TodoFilter.Create("   ", TodoStartFilter.Started, TodoDueFilter.Any).Search);
        Assert.False(TodoFilter.Create("   ", TodoStartFilter.Started, TodoDueFilter.Any).IsActive);
        Assert.Equal(TodoFilter.MaxSearchLength, TodoFilter.Create(new string('a', 500), TodoStartFilter.Started, TodoDueFilter.Any).Search!.Length);
    }

    [Fact]
    public void Serialize_RoundTrips()
    {
        var filter = new TodoFilter("milk", TodoStartFilter.AllOpen, TodoDueFilter.Next7Days);

        Assert.Equal(filter, TodoFilter.Parse(filter.Serialize()));
        Assert.Equal(TodoFilter.Default, TodoFilter.Parse(TodoFilter.Default.Serialize()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"Search":null,"Start":"Someday","Due":"42"}""")]
    public void Parse_UnreadableOrUnknown_FallsBackToTheDefault(string? stored)
    {
        Assert.Equal(TodoFilter.Default, TodoFilter.Parse(stored));
    }

    [Fact]
    public void IsNotStarted_ComparesCalendarDays()
    {
        Assert.True(TodoFilter.IsNotStarted(Item(start: Today.AddDays(1)), Today.AddHours(23)));
        Assert.False(TodoFilter.IsNotStarted(Item(start: Today.AddHours(23)), Today));
        Assert.False(TodoFilter.IsNotStarted(Item(), Today));
    }
}
