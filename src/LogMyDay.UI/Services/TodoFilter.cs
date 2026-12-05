using System.Globalization;
using System.Text.Json;
using LogMyDay.Shared.DTOs;

namespace LogMyDay.UI.Services;

/// <summary>Which open todos the Todos page shows by their start date.</summary>
public enum TodoStartFilter
{
    /// <summary>No start date, or one of today or earlier: the page's default view.</summary>
    Started = 0,

    /// <summary>A start date after today: the items the default view hides until their day.</summary>
    NotStarted = 1,

    /// <summary>Started and not started alike.</summary>
    AllOpen = 2
}

/// <summary>Which open todos the Todos page shows by their due date.</summary>
public enum TodoDueFilter
{
    Any = 0,

    /// <summary>Due before today.</summary>
    Overdue = 1,

    Today = 2,

    /// <summary>Due today or in the six days after it.</summary>
    Next7Days = 3,

    NoDueDate = 4
}

/// <summary>
/// The Todos page's search and filters, on the web and on the phone. They narrow the open items only:
/// done and skipped items keep their own Show toggles. Dates compare as the user's calendar days, as
/// the page's Overdue chip does. Each device remembers its own filter, through <see cref="Serialize"/>
/// and <see cref="Parse"/>, and nothing else.
/// </summary>
public sealed record TodoFilter(string? Search = null, TodoStartFilter Start = TodoStartFilter.Started, TodoDueFilter Due = TodoDueFilter.Any)
{
    /// <summary>Longest search kept; a longer one is cut.</summary>
    public const int MaxSearchLength = 200;

    public static TodoFilter Default { get; } = new();

    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);

    /// <summary>Whether the view differs from the default. Reordering is off then: moving an item
    /// among a subset would scramble the positions of the items it hides.</summary>
    public bool IsActive => HasSearch || Start != TodoStartFilter.Started || Due != TodoDueFilter.Any;

    /// <summary>A filter with its search trimmed, empty as null, and cut to <see cref="MaxSearchLength"/>.</summary>
    public static TodoFilter Create(string? search, TodoStartFilter start, TodoDueFilter due)
    {
        var trimmed = search?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            trimmed = null;
        }
        else if (trimmed.Length > MaxSearchLength)
        {
            trimmed = trimmed[..MaxSearchLength];
        }

        return new TodoFilter(
            trimmed,
            Enum.IsDefined(start) ? start : TodoStartFilter.Started,
            Enum.IsDefined(due) ? due : TodoDueFilter.Any);
    }

    /// <summary>Whether an open item passes the search, start and due filters on the user's
    /// <paramref name="today"/>. The caller leaves out done and skipped items.</summary>
    public bool Matches(TodoItemResponse item, DateTime today)
    {
        return MatchesStart(item, today.Date) && MatchesDue(item, today.Date) && MatchesSearch(item);
    }

    /// <summary>Whether the item's start date is after <paramref name="today"/>: the default view
    /// hides it until then.</summary>
    public static bool IsNotStarted(TodoItemResponse item, DateTime today)
    {
        return item.StartDate is DateTime start && start.Date > today.Date;
    }

    private bool MatchesStart(TodoItemResponse item, DateTime today)
    {
        return Start switch
        {
            TodoStartFilter.NotStarted => IsNotStarted(item, today),
            TodoStartFilter.AllOpen => true,
            _ => !IsNotStarted(item, today)
        };
    }

    private bool MatchesDue(TodoItemResponse item, DateTime today)
    {
        var due = item.DueDate?.Date;

        return Due switch
        {
            TodoDueFilter.Overdue => due < today,
            TodoDueFilter.Today => due == today,
            TodoDueFilter.Next7Days => due >= today && due <= today.AddDays(6),
            TodoDueFilter.NoDueDate => due == null,
            _ => true
        };
    }

    // Case and accents are ignored: "lek" finds "Lék".
    private bool MatchesSearch(TodoItemResponse item)
    {
        if (!HasSearch)
        {
            return true;
        }

        var term = Search!.Trim();

        return Contains(item.Title, term) || Contains(item.Notes, term);
    }

    private static bool Contains(string? text, string term)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    /// <summary>The stored form: the search text and the two filters' names.</summary>
    private sealed record StoredFilter(string? Search, string? Start, string? Due);

    public string Serialize()
    {
        return JsonSerializer.Serialize(new StoredFilter(Search, Start.ToString(), Due.ToString()));
    }

    /// <summary>Reads a stored filter. Anything missing, unknown or unreadable falls back to the
    /// default, so an older or hand-edited value can't break the page.</summary>
    public static TodoFilter Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return Default;
        }

        StoredFilter? value;

        try
        {
            value = JsonSerializer.Deserialize<StoredFilter>(stored);
        }
        catch (JsonException)
        {
            return Default;
        }

        if (value is null)
        {
            return Default;
        }

        var start = Enum.TryParse<TodoStartFilter>(value.Start, out var s) && Enum.IsDefined(s) ? s : TodoStartFilter.Started;
        var due = Enum.TryParse<TodoDueFilter>(value.Due, out var d) && Enum.IsDefined(d) ? d : TodoDueFilter.Any;

        return Create(value.Search, start, due);
    }
}
