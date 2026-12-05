using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;

namespace LogMyDay.UI.Services;

/// <summary>When the phone rings for a to-do with a "Remind me at" time: at that time on each day
/// the to-do is open, from its start date, as the web's browser notifications do. A one-time to-do
/// stops ringing once it is done; a recurring one rolls to the next day while the current period
/// is done or skipped, and its alarm checks the item again when it rings.</summary>
public static class TodoAlarmTimes
{
    /// <summary>To-do alarms and notifications use their own range of Android request codes and
    /// notification ids, so they never meet a reminder's (which use the reminder id).</summary>
    public const int CodeBase = 1_000_000_000;

    public static int Code(int todoId) => CodeBase + todoId;

    /// <summary>The next local time to ring, or null when the to-do no longer rings.</summary>
    public static DateTime? Next(TodoItemResponse item, DateTime nowLocal)
    {
        if (item.NotifyAt is not { } notifyAt)
        {
            return null;
        }

        if (item.IsDone && item.RecurrenceType == RecurrenceType.None)
        {
            return null;
        }

        var today = nowLocal.Date;
        if (item.StartDate is { } start && start.Date > today)
        {
            return start.Date + notifyAt.ToTimeSpan();
        }

        var todays = today + notifyAt.ToTimeSpan();

        return todays > nowLocal && !item.IsDone && !item.IsSkipped ? todays : todays.AddDays(1);
    }
}
