namespace LogMyDay.App.Services.ColorSchemes;

/// <summary>
/// One entry of the colour scheme editor as the user edits it: an exact value, or a range with one or
/// both bounds. The editor binds its inputs to these properties; <see cref="ColorSchemeEntries"/> holds
/// the rules.
/// </summary>
public sealed class ColorSchemeEntryRow
{
    public bool IsRange { get; set; }

    public double? Value { get; set; }

    public double? From { get; set; }

    public double? To { get; set; }

    public string Color { get; set; } = "#22c55e";

    public string? Label { get; set; }
}
