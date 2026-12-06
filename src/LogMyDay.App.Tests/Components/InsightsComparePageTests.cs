using AngleSharp.Dom;
using Bunit;
using LogMyDay.App.Components.Pages;
using LogMyDay.App.Services;
using LogMyDay.App.Services.Insights;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace LogMyDay.App.Tests.Components;

/// <summary>
/// Renders the Timeline Comparison page with its services faked, and checks how its rows are removed and
/// added. ComparisonRowSetTests covers the rules; these cover the page around them: which row a button
/// removes, which buttons render, and a render that happens while a row's data is still loading.
/// </summary>
public class InsightsComparePageTests : BunitContext
{
    private readonly Mock<IComparisonPreferencesService> _preferences = new();
    private readonly List<TaskCompletionSource<ComparisonDataSet>> _heldLoads = [];
    private bool _holdLoads;
    private ComparisonPreferences? _saved;

    public InsightsComparePageTests()
    {
        var activities = new Mock<IActivityApi>();
        activities.Setup(a => a.GetTags())
            .ReturnsAsync(Enumerable.Range(1, ComparisonConstants.MaxRows).Select(id => new TagResponse { Id = id, Title = $"Metric {id}" }).ToList());

        var schemes = new Mock<IColorSchemeApi>();
        schemes.Setup(s => s.GetColorSchemes()).ReturnsAsync([]);

        // Without a snapshot the page falls back to the server's culture and time zone, which is all these tests need.
        var userPreferences = new Mock<IUserPreferencesService>();
        userPreferences.Setup(p => p.GetAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Not used here"));

        var data = new Mock<IComparisonDataService>();
        data.Setup(d => d.LoadDailyValues(It.IsAny<IReadOnlyList<int>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(Load);

        _preferences.Setup(p => p.Save(It.IsAny<ComparisonPreferences>()))
            .Callback<ComparisonPreferences>(saved => _saved = saved)
            .Returns(Task.CompletedTask);

        Services.AddSingleton(activities.Object);
        Services.AddSingleton(schemes.Object);
        Services.AddSingleton(userPreferences.Object);
        Services.AddSingleton(data.Object);
        Services.AddSingleton(_preferences.Object);
        Services.AddSingleton(Mock.Of<IPageTitleService>());
        Services.AddSingleton(Mock.Of<IRecordApi>()); // for the day modal, which these tests don't open
    }

    // While _holdLoads is set, the data a reload asks for doesn't arrive until ReleaseLoads.
    private Task<ComparisonDataSet> Load()
    {
        if (!_holdLoads)
        {
            return Task.FromResult(ComparisonDataSet.Empty);
        }

        var load = new TaskCompletionSource<ComparisonDataSet>();
        _heldLoads.Add(load);

        return load.Task;
    }

    private void ReleaseLoads(IRenderedComponent<InsightsCompare> page)
    {
        _holdLoads = false;
        page.InvokeAsync(() => _heldLoads.ForEach(load => load.SetResult(ComparisonDataSet.Empty)));
    }

    // Rows 1..count, row n showing metric n. The page applies stored rows after its first render.
    private IRenderedComponent<InsightsCompare> RenderWithRows(int count)
    {
        var rows = Enumerable.Range(1, count)
            .Select(tagId => tagId == 1 ? ComparisonRowConfig.Anchor(tagId) : ComparisonRowConfig.Comparison(tagId))
            .ToList();
        _preferences.Setup(p => p.Load(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new ComparisonPreferences(ComparisonConstants.DefaultColumnCount, rows));

        var page = Render<InsightsCompare>();
        page.WaitForAssertion(() => Assert.Equal(count, RowCount(page)));

        return page;
    }

    private static int RowCount(IRenderedComponent<InsightsCompare> page) => page.FindAll("th[scope='row']").Count;

    private static string[] RemoveButtons(IRenderedComponent<InsightsCompare> page) =>
        page.FindAll("button[aria-label^='Remove row']").Select(b => b.GetAttribute("aria-label") ?? "").ToArray();

    private static IElement AddButton(IRenderedComponent<InsightsCompare> page) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Add metric");

    private int?[] SavedTags() => _saved?.Rows.Select(r => r.TagId).ToArray() ?? [];

    [Fact]
    public void TheReferenceRowNeverOffersRemove_AndNoRowDoesAtTheMinimum()
    {
        Assert.Empty(RemoveButtons(RenderWithRows(ComparisonConstants.MinRows)));
        Assert.Equal(["Remove row 2", "Remove row 3"], RemoveButtons(RenderWithRows(3)));
    }

    [Fact]
    public void RemovingAMiddleRow_RemovesThatRow()
    {
        var page = RenderWithRows(4);

        page.Find("button[aria-label='Remove row 2']").Click();

        Assert.Equal(3, RowCount(page));
        Assert.Equal([1, 3, 4], SavedTags());
    }

    [Fact]
    public void RemovingTheLastRowWhileTheDataLoads_AndClickingItAgain_KeepsThePageWorking()
    {
        var page = RenderWithRows(4);
        _holdLoads = true;

        // The page renders while the reload waits for data: the rows are already three, the view still four.
        page.Find("button[aria-label='Remove row 4']").Click();
        // A second click on the same row, against that stale view.
        page.Find("button[aria-label='Remove row 4']").Click();
        ReleaseLoads(page);

        page.WaitForAssertion(() => Assert.Equal(3, RowCount(page)));
        Assert.Equal([1, 2, 3], SavedTags());
    }

    [Fact]
    public void AddingStopsAtTheRowLimit()
    {
        var page = RenderWithRows(ComparisonConstants.MaxRows - 1);

        AddButton(page).Click();

        Assert.Equal(ComparisonConstants.MaxRows, RowCount(page));
        Assert.True(AddButton(page).HasAttribute("disabled"));
    }
}
