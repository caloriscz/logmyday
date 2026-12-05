using AngleSharp.Dom;
using Bunit;
using LogMyDay.App.Components.Pages;
using LogMyDay.App.Services;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace LogMyDay.App.Tests.Components;

/// <summary>
/// Renders the Color Schemes page with its services faked, and checks what its entry rows show and save.
/// ColorSchemeEntriesTests covers the rules; these cover the markup, where the bool-bound select once
/// showed nothing selected and lost what was typed.
/// </summary>
public class ColorSchemesPageTests : BunitContext
{
    private readonly Mock<IColorSchemeApi> _api = new();

    public ColorSchemesPageTests()
    {
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(Mock.Of<IPageTitleService>());
    }

    private static ColorSchemeEntryResponse Entry(double? from, double? to, int sortOrder) =>
        new() { RangeFrom = from, RangeTo = to, Color = "#22c55e", SortOrder = sortOrder };

    private IRenderedComponent<ColorSchemes> RenderWith(params ColorSchemeResponse[] schemes)
    {
        _api.Setup(a => a.GetColorSchemes()).ReturnsAsync(schemes.ToList());

        return Render<ColorSchemes>();
    }

    private IRenderedComponent<ColorSchemes> EditScheme(params ColorSchemeEntryResponse[] entries)
    {
        var page = RenderWith(new ColorSchemeResponse { Id = 7, Name = "Pain", Entries = entries.ToList() });
        Button(page, "Edit").Click();

        return page;
    }

    private static IElement Button(IRenderedComponent<ColorSchemes> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text);

    private static string[] Values(IRenderedComponent<ColorSchemes> page, string ariaLabel) =>
        page.FindAll($"input[aria-label='{ariaLabel}']").Select(i => i.GetAttribute("value") ?? "").ToArray();

    [Fact]
    public void EachEntryShowsItsTypeAsTheSelectedOption()
    {
        var page = EditScheme(Entry(1, 2, sortOrder: 0), Entry(3, 3, sortOrder: 1));

        var selected = page.FindAll("select[aria-label='Entry type']")
            .Select(s => s.QuerySelectorAll("option[selected]").Select(o => o.TextContent).ToArray());

        Assert.Equal([["Range"], ["Exact"]], selected);
    }

    [Fact]
    public void SwitchingAnEntryToRangeAndBack_KeepsTheTypedNumber()
    {
        var page = RenderWith();
        Button(page, "New Scheme").Click();
        Button(page, "Add entry").Click();

        page.Find("input[aria-label='Exact value']").Change(new ChangeEventArgs { Value = "4" });
        page.Find("select[aria-label='Entry type']").Change(new ChangeEventArgs { Value = "range" });

        Assert.Equal(["4"], Values(page, "Range minimum"));
        Assert.Equal(["4"], Values(page, "Range maximum"));

        page.Find("select[aria-label='Entry type']").Change(new ChangeEventArgs { Value = "exact" });

        Assert.Equal(["4"], Values(page, "Exact value"));
    }

    [Fact]
    public async Task SavingAnUnchangedScheme_SendsBackTheEntriesItLoaded()
    {
        ColorSchemeRequest? sent = null;
        _api.Setup(a => a.UpdateColorScheme(7, It.IsAny<ColorSchemeRequest>()))
            .Callback<int, ColorSchemeRequest>((_, request) => sent = request)
            .Returns(Task.CompletedTask);
        var page = EditScheme(Entry(null, 0, sortOrder: 0), Entry(1, 2, sortOrder: 1), Entry(3, 3, sortOrder: 2));

        await page.Find("form").SubmitAsync();

        Assert.NotNull(sent);
        Assert.Equal([(null, 0d), (1d, 2d), (3d, 3d)], sent.Entries.Select(e => (e.RangeFrom, e.RangeTo)));
    }

    [Fact]
    public void RemovingAnEntry_RemovesThatRowOnly()
    {
        var page = EditScheme(Entry(1, 1, sortOrder: 0), Entry(2, 2, sortOrder: 1), Entry(3, 3, sortOrder: 2));

        page.FindAll("button[title='Remove entry']")[1].Click();

        Assert.Equal(["1", "3"], Values(page, "Exact value"));
    }
}
