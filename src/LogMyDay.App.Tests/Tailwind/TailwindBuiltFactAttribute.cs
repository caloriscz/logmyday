namespace LogMyDay.App.Tests.Tailwind;

/// <summary>
/// A test that reads the generated Tailwind stylesheet, src/ui/dist/css/tailwind.css. It is skipped,
/// and says so, when that file is missing or older than a source Tailwind reads: then it can't tell
/// which classes Tailwind generates, and passing on a stale file would hide a no-op class. The real
/// build writes the file (dotnet build or dotnet test without -p:SkipBuildTailwindCSS=true, or
/// npm run build in src/ui).
/// </summary>
public sealed class TailwindBuiltFactAttribute : FactAttribute
{
    public TailwindBuiltFactAttribute()
    {
        var reason = WhyNotFresh();
        if (reason != null)
        {
            Skip = $"{reason} Run the real build to check classes: dotnet test without -p:SkipBuildTailwindCSS=true, or npm run build in src/ui.";
        }
    }

    private static string? WhyNotFresh()
    {
        var css = new FileInfo(ClassScanner.TailwindCss);

        if (!css.Exists)
        {
            return "src/ui/dist/css/tailwind.css doesn't exist.";
        }

        var newer = TailwindSources().FirstOrDefault(f => File.GetLastWriteTimeUtc(f) > css.LastWriteTimeUtc);

        return newer == null
            ? null
            : $"src/ui/dist/css/tailwind.css is older than {SourceTree.Relative(newer)}.";
    }

    // What the Tailwind build reads: the markup it scans (the @source lines of src/ui/src/css) and
    // the stylesheet source itself.
    private static IEnumerable<string> TailwindSources()
    {
        foreach (var project in new[] { "LogMyDay.App", "LogMyDay.App.Mobile", "LogMyDay.UI" })
        {
            foreach (var pattern in new[] { "*.razor", "*.cshtml", "*.html" })
            {
                foreach (var file in SourceTree.Files(project, pattern))
                {
                    yield return file;
                }
            }
        }

        foreach (var file in SourceTree.Files(Path.Combine("ui", "src"), "*.css"))
        {
            yield return file;
        }
    }
}
