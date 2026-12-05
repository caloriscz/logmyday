using System.ComponentModel.DataAnnotations;
using LogMyDay.Domain.Enums;

namespace LogMyDay.Shared.DTOs;

public class ReminderRequest
{
    [Required]
    [MaxLength(500)]
    public required string Title { get; set; }

    public string? Notes { get; set; }

    public TimeOnly? NotifyAt { get; set; }

    public int DisplayOrder { get; set; } = 0;

    public RecurrenceType RecurrenceType { get; set; } = RecurrenceType.Daily;

    public AutoLogMode AutoLogMode { get; set; } = AutoLogMode.Add;

    public DateOnly? MonitorFromDate { get; set; }

    public DateOnly? MonitorToDate { get; set; }

    public int? CompletionTagId { get; set; }

    public bool AllowUnfilled { get; set; }

    /// <summary>For a reminder on a record type: the values its record form starts with, one per
    /// field; fields left out start with their own default. Null keeps the stored ones (a client
    /// that doesn't know them), an empty list clears them. Changing the completion target to another
    /// tag or record type drops them.</summary>
    public List<RecordFieldDefault>? RecordDefaults { get; set; }
}
