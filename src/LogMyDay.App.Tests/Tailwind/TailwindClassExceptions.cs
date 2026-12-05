namespace LogMyDay.App.Tests.Tailwind;

/// <summary>
/// Findings the class check lets through. <see cref="Allowed"/> holds the classes that work although the
/// check can't see it, each with its reason; keep it short. <see cref="KnownNoOps"/> holds the classes
/// that already did nothing when the check was added: they are defects to fix, not permissions. Fixing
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

    // Found on 2026-12-05 when the check was added (Taskino a8beffd6, C). None of these classes has a
    // rule in the stylesheets the page loads.
    public static IReadOnlyList<Entry> KnownNoOps { get; } =
    [
        // Bootstrap layout and component classes; neither app loads Bootstrap.
        .. NoOps("LogMyDay.App/Components/Pages/Settings.razor", "Bootstrap classes and Font Awesome icons; the web app loads neither",
            "alert-dismissible", "bg-primary", "bg-secondary", "btn-close", "col-lg-8", "col-md-6", "col-xl-6", "d-flex",
            "fa-check-circle", "fa-cog", "fa-exclamation-circle", "fa-info-circle", "fa-robot", "fa-save", "fa-undo", "fade", "fas",
            "form-check", "form-check-label", "form-range", "form-switch", "h3", "justify-content-between", "show",
            "spinner-border", "spinner-border-sm", "text-muted", "text-primary", "visually-hidden"),
        .. NoOps("LogMyDay.App.Mobile/Components/Pages/Users.razor", "Bootstrap classes; the mobile app doesn't load Bootstrap",
            "align-items-center", "align-items-md-center", "align-items-start", "bg-primary", "bg-secondary", "bg-success",
            "border-primary", "btn-outline-danger", "col-lg-3", "col-md-6", "col-xl-4", "col-xl-8", "d-block", "d-flex",
            "d-lg-block", "d-lg-none", "d-none", "flex-column", "flex-md-row", "form-check", "form-check-label", "form-text",
            "fw-semibold", "g-2", "g-3", "g-4", "justify-content-between", "justify-content-end", "mt-lg-4", "small",
            "spinner-border", "spinner-border-sm", "table-hover", "table-light", "table-responsive", "text-danger", "text-muted",
            "visually-hidden"),
        .. NoOps("LogMyDay.App.Mobile/Components/Pages/Diagnostics.razor", "Bootstrap classes; the mobile app doesn't load Bootstrap",
            "align-items-center", "align-items-md-center", "align-items-start", "d-flex", "flex-column", "flex-md-row",
            "fw-semibold", "justify-content-between", "list-group", "list-group-item", "small", "text-muted"),
        .. NoOps("LogMyDay.App.Mobile/Components/Pages/ScanMappings.razor", "Bootstrap modal classes; the mobile app doesn't load Bootstrap",
            "fade", "modal-dialog", "modal-dialog-centered", "modal-fullscreen-sm-down"),
        .. NoOps("LogMyDay.UI/Components/Tools/AdvancedBreathing.razor", "Bootstrap classes; neither app loads Bootstrap",
            "col-lg-10", "justify-content-center", "small", "text-muted"),

        // Bootstrap Icons on the web, which doesn't load bootstrap-icons.css (app.css has the import
        // commented out), so these icons don't show.
        .. NoOps("LogMyDay.App/Components/TodoListsPanel.razor", "Bootstrap Icons; the web app doesn't load bootstrap-icons.css",
            "bi", "bi-check-lg", "bi-grip-vertical", "bi-x-lg"),

        // Classes of the tailwind-scrollbar plugin, which the build doesn't use.
        .. NoOps("LogMyDay.App/Components/Shared/SearchableSelect.razor", "tailwind-scrollbar plugin classes; the plugin isn't installed",
            "dark:scrollbar-thumb-slate-600", "scrollbar-thin", "scrollbar-thumb-slate-700", "scrollbar-track-transparent"),
        .. NoOps("LogMyDay.App.Mobile/Components/Shared/SearchableSelect.razor", "tailwind-scrollbar plugin classes; the plugin isn't installed",
            "dark:scrollbar-thumb-slate-600", "scrollbar-thin", "scrollbar-thumb-slate-700", "scrollbar-track-transparent"),

        // Tailwind v3; v4 writes the opacity as a modifier (bg-gray-600/75).
        .. NoOps("LogMyDay.App/Components/Shared/AddActivityModal.razor", "Tailwind v3 class removed in v4",
            "bg-opacity-75")
    ];

    public static IEnumerable<Entry> All => Allowed.Concat(KnownNoOps);

    public static bool Allows(ClassFinding finding) => All.Any(e => e.Matches(finding));

    private static IEnumerable<Entry> NoOps(string file, string why, params string[] tokens) => tokens.Select(t => new Entry(file, t, why));
}
