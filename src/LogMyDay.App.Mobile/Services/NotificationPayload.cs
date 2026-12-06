using System;

namespace LogMyDay.App.Mobile.Services;

public sealed class NotificationPayload
{
    public int NotificationId { get; init; }

    public int? TagId { get; init; }

    public string? TagName { get; init; }

    public DateOnly? LocalDate { get; init; }

    public int? TodoItemId { get; init; }

    /// <summary>A to-do item's "Remind me at" alarm. <see cref="TodoItemId"/> is a reminder's id
    /// (the name predates the Reminder entity); this one is a to-do's.</summary>
    public int? TodoId { get; init; }

    public bool AutoComplete { get; init; }
}
