using LogMyDay.App.Mobile.Services.Diagnostics;
using LogMyDay.Shared.DTOs;
using LogMyDay.UI.Services;
using Microsoft.Extensions.Logging;

namespace LogMyDay.App.Mobile.Services;

/// <summary>
/// Arms the phone's alarms for to-dos with a "Remind me at" time (<see cref="TodoAlarmTimes"/>):
/// one alarm per to-do, for its next ring. The alarm handler checks the to-do when it rings and arms
/// the next one, so a to-do keeps ringing daily without the Todos page being opened.
///
/// Kept apart from <see cref="ReminderNotificationScheduler"/>: to-do ids come from another table,
/// so their alarms use their own request codes and their own snapshot, and the reminders' ghost
/// sweep never sees them.
/// </summary>
public class TodoNotificationScheduler
{
    private readonly INotificationManagerService _notificationService;
    private readonly IDiagnosticStore _diag;
    private readonly ILogger<TodoNotificationScheduler> _logger;

    /// <summary>For the Android alarm handler, which the OS constructs outside DI.</summary>
    public static TodoNotificationScheduler? Instance { get; private set; }

    public TodoNotificationScheduler(
        INotificationManagerService notificationService,
        IDiagnosticStore diag,
        ILogger<TodoNotificationScheduler> logger)
    {
        _notificationService = notificationService;
        _diag = diag;
        _logger = logger;
        Instance = this;
    }

    /// <summary>Arms every to-do that rings and cancels the alarms of those that no longer do
    /// (done, deleted, time cleared).</summary>
    public void ScheduleAll(IEnumerable<TodoListResponse> lists, string trigger)
    {
        var now = DateTime.Now;
        var ringing = new HashSet<int>();
        foreach (var item in lists.SelectMany(l => l.Items))
        {
            if (TodoAlarmTimes.Next(item, now) is { } next)
            {
                Arm(item.Id, item.Title, item.Notes, next.ToUniversalTime());
                ringing.Add(item.Id);
            }
        }

        foreach (var stale in ArmedAlarmStore.GetAllTodos().Where(a => !ringing.Contains(a.ItemId)).ToList())
        {
            Cancel(stale.ItemId, "stale");
        }

        LogDiag($"event=armed surface=mobile kind=todo count={ringing.Count} trigger={trigger}");
    }

    /// <summary>Arms the next ring of one to-do, or cancels its alarm when it no longer rings.</summary>
    public void ScheduleNext(TodoItemResponse item)
    {
        if (TodoAlarmTimes.Next(item, DateTime.Now) is { } next)
        {
            Arm(item.Id, item.Title, item.Notes, next.ToUniversalTime());
        }
        else
        {
            Cancel(item.Id, "not-ringing");
        }
    }

    public void Arm(int todoId, string title, string? notes, DateTime fireAtUtc)
    {
        var current = ArmedAlarmStore.GetAllTodos().FirstOrDefault(a => a.ItemId == todoId);
        _notificationService.CancelTodoAlarm(todoId);
        _notificationService.SendNotification(
            NotificationTitle(title),
            notes ?? string.Empty,
            fireAtUtc,
            new NotificationPayload { NotificationId = todoId, TodoId = todoId });

        // Durable snapshot, so a reboot can re-arm the alarm without credentials or network.
        ArmedAlarmStore.UpsertTodo(new ArmedAlarm(todoId, fireAtUtc, title, notes));

        if (current?.FireAtUtc != fireAtUtc)
        {
            LogDiag($"event=scheduled kind=todo itemId={todoId} surface=mobile fireAtUtc={fireAtUtc:o}");
        }
    }

    public void Cancel(int todoId, string reason)
    {
        _notificationService.CancelTodoAlarm(todoId);
        ArmedAlarmStore.RemoveTodo(todoId);
        _logger.LogDebug("Cancelled to-do alarm {TodoId}: {Reason}", todoId, reason);
        LogDiag($"event=cancelled kind=todo itemId={todoId} surface=mobile reason={reason}");
    }

    /// <summary>The alarm rang: its snapshot entry goes, and is returned so the handler can arm the
    /// next ring even when it can't reach the server.</summary>
    public static ArmedAlarm? TakeFired(int todoId)
    {
        var fired = ArmedAlarmStore.GetAllTodos().FirstOrDefault(a => a.ItemId == todoId);
        ArmedAlarmStore.RemoveTodo(todoId);

        return fired;
    }

    public static string NotificationTitle(string title) => $"To-do: {title}";

    private void LogDiag(string body)
    {
        _diag.Record("reminder-diag", body);
    }
}
