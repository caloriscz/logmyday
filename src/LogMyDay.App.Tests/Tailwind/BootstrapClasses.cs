namespace LogMyDay.App.Tests.Tailwind;

/// <summary>
/// Bootstrap class names the pages must not use. Neither app loads Bootstrap's stylesheet, so such a class
/// gets only what app.css or a scoped stylesheet happens to say about it: often a dark-mode colour and
/// nothing else, which is enough to pass <see cref="TailwindClassTests.EveryClassHasACssRule"/> while the
/// layout or input styling the markup expects never arrives. Use Tailwind classes or the app's own
/// components (form-input, form-checkbox, card, btn and the other @utility components in
/// src/ui/src/css/tailwind.css).
/// </summary>
/// <remarks>
/// Left out: names Tailwind generates (container, table, align-middle, text-end, collapse and the like),
/// the app's @utility components, and the Bootstrap names app.css styles on purpose (card-title, and
/// btn-outline-secondary on the phone). If the Tailwind theme or app.css ever defines one of these names
/// on purpose, take it off the list.
/// </remarks>
public static class BootstrapClasses
{
    private static readonly string[] Breakpoints = ["sm", "md", "lg", "xl", "xxl"];

    private const string Named = """
        row col col-auto container-fluid
        d-none d-inline d-inline-block d-block d-grid d-flex d-inline-flex d-table
        flex-column flex-column-reverse flex-fill
        justify-content-start justify-content-end justify-content-center justify-content-between justify-content-around justify-content-evenly
        align-items-start align-items-end align-items-center align-items-baseline align-items-stretch
        align-self-start align-self-end align-self-center align-self-baseline align-self-stretch
        text-muted text-body text-body-secondary text-primary text-secondary text-success text-danger text-warning text-info text-light text-dark
        text-white-50 text-black-50 text-truncate text-decoration-none text-decoration-underline
        fw-bold fw-bolder fw-semibold fw-medium fw-normal fw-light fw-lighter fst-italic fst-normal
        fs-1 fs-2 fs-3 fs-4 fs-5 fs-6 lh-1 lh-sm lh-base lh-lg small lead
        bg-light bg-dark bg-primary bg-secondary bg-success bg-danger bg-warning bg-info bg-body bg-body-secondary bg-body-tertiary bg-gradient
        border-primary border-secondary border-success border-danger border-warning border-info border-light border-dark
        rounded-pill rounded-circle
        form-control form-control-sm form-control-lg form-control-plaintext form-control-color
        form-check form-check-input form-check-label form-check-inline form-check-reverse form-switch form-floating form-text form-range
        form-select-sm form-select-lg col-form-label
        input-group input-group-text input-group-sm input-group-lg
        is-valid is-invalid valid-feedback invalid-feedback was-validated
        btn-outline-primary btn-outline-success btn-outline-danger btn-outline-warning btn-outline-info btn-outline-light btn-outline-dark
        btn-light btn-dark btn-info btn-close btn-group btn-group-sm btn-group-lg btn-toolbar
        card-text card-subtitle card-img-top card-group
        list-group list-group-item list-group-flush list-group-item-action list-unstyled list-inline list-inline-item
        table-striped table-hover table-sm table-bordered table-borderless table-responsive table-light table-dark table-active
        modal modal-dialog modal-dialog-centered modal-dialog-scrollable modal-title modal-sm modal-lg modal-xl fade
        spinner-border spinner-border-sm spinner-grow visually-hidden visually-hidden-focusable
        progress progress-bar pagination page-item page-link breadcrumb breadcrumb-item
        accordion accordion-item accordion-button img-fluid img-thumbnail stretched-link
        alert-primary alert-secondary alert-light alert-dark alert-dismissible alert-heading alert-link
        """;

    public static IReadOnlySet<string> Names { get; } = Build();

    private static HashSet<string> Build()
    {
        var names = Named.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var widths = Enumerable.Range(1, 12).Select(n => n.ToString()).Append("auto").ToList();

        // The grid: col-md-6, offset-lg-2, row-cols-sm-3, container-xl. Tailwind's own col-6 (grid-column: 6) stays allowed.
        foreach (var bp in Breakpoints)
        {
            names.Add($"col-{bp}");
            names.Add($"container-{bp}");
            names.UnionWith(widths.Select(w => $"col-{bp}-{w}"));
            names.UnionWith(Enumerable.Range(0, 12).Select(n => $"offset-{bp}-{n}"));
            names.UnionWith(Enumerable.Range(1, 6).Select(n => $"row-cols-{bp}-{n}"));
            names.UnionWith(new[] { "none", "inline", "inline-block", "block", "grid", "flex", "inline-flex" }.Select(d => $"d-{bp}-{d}"));
        }

        names.UnionWith(Enumerable.Range(1, 11).Select(n => $"offset-{n}"));
        names.UnionWith(Enumerable.Range(1, 6).Select(n => $"row-cols-{n}"));
        names.UnionWith(Enumerable.Range(0, 6).SelectMany(n => new[] { $"g-{n}", $"gx-{n}", $"gy-{n}" }));

        return names;
    }
}
