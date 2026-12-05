using System.Text.Json.Serialization;
using LogMyDay.Domain.Enums;

namespace LogMyDay.Shared.DTOs;

public class ReminderResponse
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public string? Notes { get; set; }
    public TimeOnly? NotifyAt { get; set; }
    public bool IsDone { get; set; }
    public DateTime? DoneAt { get; set; }
    public bool IsSkipped { get; set; }
    public int DisplayOrder { get; set; }
    public DateTime DateCreated { get; set; }
    public RecurrenceType RecurrenceType { get; set; }
    public AutoLogMode AutoLogMode { get; set; }
    public DateOnly? MonitorFromDate { get; set; }
    public DateOnly? MonitorToDate { get; set; }
    public int? CompletionTagId { get; set; }
    public string? CompletionTagName { get; set; }
    public int? CompletionTagInputTypeId { get; set; }

    /// <summary>The completion target is a record type: completing opens its record form, and the
    /// completion names the saved record.</summary>
    public bool CompletionIsRecordType { get; set; }
    public bool AllowUnfilled { get; set; }

    /// <summary>For a reminder on a record type: the values its record form starts with, in field
    /// order; left out of the JSON when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RecordFieldDefault>? RecordDefaults { get; set; }

    /// <summary>The trigger that created this reminder for one day, if any.</summary>
    public int? TriggerId { get; set; }
    public string? TriggerName { get; set; }

    public bool IsTagDayLocked { get; set; }

    /// <summary>Today's notification moved to this later time (UTC); null when it wasn't moved, the
    /// time has passed, or the reminder is done or skipped.</summary>
    public DateTime? SnoozedUntil { get; set; }

    /// <summary>Reminders the user's triggers set when completing logged its value; only on a
    /// completion, and left out of the JSON when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TriggeredReminder>? Reminders { get; set; }

    /// <summary>
    /// True when <paramref name="date"/> falls inside the reminder's monitoring window. Both bounds
    /// are independent — an end date alone still closes the window.
    ///
    /// The API returns every reminder regardless of its window and each surface filters locally, so
    /// notification scheduling must apply this too. Without it, a reminder whose window has ended
    /// keeps arming alarms and firing while being invisible in the UI.
    /// </summary>
    public bool IsWithinMonitoringWindow(DateOnly date)
    {
        if (MonitorFromDate.HasValue && date < MonitorFromDate.Value)
        {
            return false;
        }

        if (MonitorToDate.HasValue && date > MonitorToDate.Value)
        {
            return false;
        }

        return true;
    }
}
