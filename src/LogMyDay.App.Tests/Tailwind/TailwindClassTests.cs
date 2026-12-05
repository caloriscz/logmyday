namespace LogMyDay.App.Tests.Tailwind;

/// <summary>
/// Every class the web and mobile apps use must have a CSS rule. Tailwind emits nothing for a class it
/// can't resolve (a v3 class such as <c>bg-opacity-75</c>, a plugin's class the build doesn't have, a
/// typo) or never sees whole (<c>w-@size</c>), and the page renders as if the class weren't there: no
/// error, no log line. See logmyday.wiki/docs/architecture/blazor-ui-failure-modes.md.
/// </summary>
public class TailwindClassTests
{
    [TailwindBuiltFact]
    public void EveryClassHasACssRule()
    {
        var findings = ClassScanner.FindClassesWithoutRules()
            .Where(f => !TailwindClassExceptions.Allows(f))
            .Select(f => f.ToString())
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        Assert.True(findings.Count == 0,
            "These classes have no CSS rule, so they do nothing. Use a class Tailwind generates, or one a stylesheet the page loads defines:\n"
            + string.Join("\n", findings));
    }

    [Fact]
    public void NoClassAttributeBuildsAClassNameFromPieces()
    {
        var findings = ClassScanner.FindInterpolatedClasses()
            .Where(f => !TailwindClassExceptions.Allows(f))
            .Select(f => f.ToString())
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        Assert.True(findings.Count == 0,
            "Tailwind only generates classes it finds written out whole. Write each class in full, e.g. a switch that returns \"w-20\" or \"w-16\":\n"
            + string.Join("\n", findings));
    }

    [TailwindBuiltFact]
    public void NoClassListInCodeBuildsAClassNameFromPieces()
    {
        var findings = ClassScanner.FindInterpolatedClasses(ClassScanner.Vocabulary())
            .Where(f => !TailwindClassExceptions.Allows(f))
            .Select(f => f.ToString())
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        Assert.True(findings.Count == 0,
            "Tailwind only generates classes it finds written out whole. Write each class in full:\n"
            + string.Join("\n", findings));
    }

    [Fact]
    public void NoPageUsesABootstrapClass()
    {
        var findings = ClassScanner.FindUsesOf(BootstrapClasses.Names)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        Assert.True(findings.Count == 0,
            "Neither app loads Bootstrap, so these classes get at most a stray rule from app.css. Use Tailwind classes or the app's components (form-input, form-checkbox, card, btn...):\n"
            + string.Join("\n", findings));
    }

    [TailwindBuiltFact]
    public void EveryExceptionIsStillNeeded()
    {
        var findings = ClassScanner.FindClassesWithoutRules()
            .Concat(ClassScanner.FindInterpolatedClasses(ClassScanner.Vocabulary()))
            .ToList();

        var unused = TailwindClassExceptions.All
            .Where(e => !findings.Any(e.Matches))
            .Select(e => $"{e.File}: \"{e.Token}\"")
            .ToList();

        Assert.True(unused.Count == 0,
            "These exceptions in TailwindClassExceptions no longer match anything; remove them:\n" + string.Join("\n", unused));
    }

    // A stand-in for the generated stylesheet.
    private static readonly TailwindVocabulary Sample = new(
        ["ring-inset", "ring-2", "focus-visible:ring-2", "w-20", "min-w-20", "bg-gray-600", "inset-0", "absolute", "flex"],
        ["ring", "w", "min", "bg", "inset", "absolute", "flex"]);

    private static List<string> WithoutRule(IEnumerable<ClassFinding> uses)
        => uses.Where(u => u.Problem == ClassProblem.NoRule && !Sample.Classes.Contains(u.Token)).Select(u => u.ToString()).ToList();

    private static List<string> Interpolated(IEnumerable<ClassFinding> uses)
        => uses.Where(u => u.Problem == ClassProblem.Interpolated).Select(u => u.Token).ToList();

    [Fact]
    public void ANoOpClassInAClassAttribute_IsReportedWithItsFile()
    {
        const string razor = """<th class="flex focus-visible:ring-2 focus-visible:ring-insett">Day</th>""";

        Assert.Equal(["Pages/Insights.razor: \"focus-visible:ring-insett\" has no CSS rule"],
            WithoutRule(ClassScanner.ScanRazor(razor, "Pages/Insights.razor", Sample)));
    }

    [Fact]
    public void TheStringsAClassExpressionReturns_AreChecked_ButNotItsArguments()
    {
        const string razor = """<a class="flex @(IsActive("/todos") ? "bg-gray-600" : "bg-opacity-75") @ExtraCss">Todos</a>""";

        Assert.Equal(["Nav.razor: \"bg-opacity-75\" has no CSS rule"], WithoutRule(ClassScanner.ScanRazor(razor, "Nav.razor", Sample)));
    }

    [Fact]
    public void AClassListInCode_IsChecked_ButKeysAndCodesAreNot()
    {
        const string razor = """
            <div class="@HeaderCss"></div>
            @code {
                private string HeaderCss => _wide ? "min-w-20 focus-visible:ring-insett" : "w-20";
                private const string CacheControl = "no-store";
                private const string Message = "Couldn't reach the server.";
            }
            """;

        Assert.Equal(["Page.razor: \"focus-visible:ring-insett\" has no CSS rule"], WithoutRule(ClassScanner.ScanRazor(razor, "Page.razor", Sample)));
    }

    [Fact]
    public void AClassNameBuiltFromPieces_IsReported()
    {
        const string razor = """
            <div class="flex w-@size">a</div>
            <div class="@(_wide ? "w-20" : "min-w-20")">b</div>
            @code {
                private string Css => $"w-{_columns} absolute";
            }
            """;

        Assert.Equal(["w-@size", "w-{_columns}"], Interpolated(ClassScanner.ScanRazor(razor, "Page.razor", Sample)));
    }

    [Fact]
    public void RazorCommentsAndStyleBlocks_AreNotScanned()
    {
        const string razor = """
            @* <div class="focus-visible:ring-insett"></div> *@
            <style>.legend { color: red; }</style>
            <div class="flex"></div>
            """;

        Assert.Empty(WithoutRule(ClassScanner.ScanRazor(razor, "Page.razor", Sample)));
    }

    [Fact]
    public void CssClassesUnescapesTailwindSelectors()
    {
        const string css = ".dark\\:bg-sky-500\\/20:where(.dark,.dark *){} .\\32 xl\\:grid-cols-4{} .min-w-\\[48px\\]{} .focus-visible\\:ring-2:focus-visible{} /* .commented{} */";

        var classes = CssClasses.Parse(css);

        Assert.Contains("dark:bg-sky-500/20", classes);
        Assert.Contains("2xl:grid-cols-4", classes);
        Assert.Contains("min-w-[48px]", classes);
        Assert.Contains("focus-visible:ring-2", classes);
        Assert.DoesNotContain("commented", classes);
    }
}
