namespace LogMyDay.Shared.DTOs;

/// <summary>Moves today's notification of a reminder to a later time today.</summary>
public class ReminderSnoozeRequest
{
    /// <summary>When the notification fires again (UTC). Later than now and still today in the
    /// user's time zone.</summary>
    public DateTime Until { get; set; }
}
