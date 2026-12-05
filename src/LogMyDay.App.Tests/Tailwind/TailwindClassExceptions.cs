namespace LogMyDay.App.Tests.Tailwind;

/// <summary>
/// Findings the class check lets through. <see cref="Allowed"/> holds the classes that work although the
/// check can't see it, each with its reason; keep it short. <see cref="KnownNoOps"/> holds classes found
/// to do nothing that can't be fixed in the same change: they are defects to fix, not permissions. Fixing
/// one means removing its entry, and <c>EveryExceptionIsStillNeeded</c> fails until it's removed.
/// </summary>
public static class TailwindClassExceptions
{
    public sealed record Entry(string File, string Token, string Why)
    {
        public bool Matches(ClassFinding finding) => finding.File == File && finding.Token == Token;
    }

    public static IReadOnlyList<Entry> Allowed { get; } =
    [
        new("LogMyDay.App.Mobile/Components/Pages/Todos.razor",
            "bi-@(_copiedItemId == item.Id ? \"check-lg\" : \"clipboard\")",
            "A Bootstrap Icons name. bootstrap-icons.css ships every icon, so a built name works; Tailwind isn't involved.")
    ];

    // Classes that already did nothing when they were found, listed per file with the reason until the
    // page is fixed. Empty: everything the check found when it was added (2026-12-05) has been fixed.
    public static IReadOnlyList<Entry> KnownNoOps { get; } = [];

    public static IEnumerable<Entry> All => Allowed.Concat(KnownNoOps);

    public static bool Allows(ClassFinding finding) => All.Any(e => e.Matches(finding));
}
