using System.Globalization;

namespace LogMyDay.UI.Services;

/// <summary>The activity form's "Go to &lt;day&gt; after saving": a page that shows one day offers it when
/// the form is on another day, for a new activity or an edited one, so that the page can follow the save.</summary>
public static class GoToDayOption
{
    /// <summary>Whether the form offers it: the page shows a day, and the form's day is another one.</summary>
    public static bool IsOffered(DateTime? shownDay, DateTime formDay)
        => shownDay is DateTime day && day.Date != formDay.Date;

    /// <summary>The option's text, with the form's day in the user's culture.</summary>
    public static string Label(DateTime formDay, CultureInfo culture)
        => $"Go to {formDay.ToString("D", culture)} after saving";
}
