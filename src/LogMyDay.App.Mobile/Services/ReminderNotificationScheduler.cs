using LogMyDay.App.Mobile.Services.Diagnostics;
using LogMyDay.Shared.DTOs;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

namespace LogMyDay.App.Mobile.Services;

/// <summary>
/// Schedules and cancels native Android alarms for Reminder-type TodoItems that have a NotifyAt time.
/// Uses TodoItem.Id as the deterministic PendingIntent request code so alarms survive app restarts.
///
/// Maintains an in-memory <see cref="_activeAlarms"/> map so the diagnostic event stream only fires
/// on real state transitions — re-running <see cref="ScheduleAll"/> with the same lists no longer
/// spams the log with redundant cancel/schedule rows.
/// </summary>
public class ReminderNotificationScheduler
{
    private readonly INotificationManagerService _notificationService;
    private readonly IDiagnosticStore _diag;
    private readonly ILogger<ReminderNotificationScheduler> _logger;

    /// <summary>itemId → currently-scheduled fire time (UTC). Source of truth for diag emit.</summary>
    private readonly Dictionary<int, DateTime> _activeAlarms = new();
    private readonly object _lock = new();

    /// <summary>Every TodoItem.Id this device has ever scheduled an alarm for (persistent across
    /// restarts via <see cref="Preferences"/>). The ghost-alarm sweep walks this set and cancels
    /// any code that isn't in the current live reminder set — catches orphans left over from
    /// older builds (e.g., the removed tag-notification path's <c>NudgeInterval=15min</c> alarms).</summary>
    private readonly HashSet<int> _everScheduledIds = new();

    private const string EverScheduledIdsPrefsKey = "reminder-diag.ever-scheduled-ids";

    /// <summary>Singleton accessor so the Android <c>AlarmHandler</c> can post a diagnostic
    /// fire-event from the broadcast receiver (which is constructed by the OS, not DI).</summary>
    public static ReminderNotificationScheduler? Instance { get; private set; }

    public ReminderNotificationScheduler(
        INotificationManagerService notificationService,
        IDiagnosticStore diag,
        ILogger<ReminderNotificationScheduler> logger)
    {
        _notificationService = notificationService;
        _diag = diag;
        _logger = logger;
        Instance = this;
        LoadEverScheduledIds();
    }

    private void LoadEverScheduledIds()
    {
        var raw = Preferences.Get(EverScheduledIdsPrefsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out var id))
            {
                _everScheduledIds.Add(id);
            }
        }
    }

    private void SaveEverScheduledIds()
    {
        Preferences.Set(EverScheduledIdsPrefsKey, string.Join(",", _everScheduledIds));
    }

    private void RememberScheduledId(int id)
    {
        lock (_lock)
        {
            if (_everScheduledIds.Add(id))
            {
                SaveEverScheduledIds();
            }
        }
    }

    public void ScheduleAll(IList<ReminderResponse> reminders, string trigger = "app")
    {
        var seenFireTimes = new Dictionary<DateTime, int>();
        var armed = 0;

        // Recurring reminders always arm their next occurrence. Being done/skipped TODAY only rolls
        // the alarm to tomorrow (see CalculateNextFireTime) — it must NOT cancel the alarm, or a
        // reminder completed today would silently lose tomorrow's notification. Explicit
        // cancellation happens on completion (CancelItem) and for deleted reminders (SweepGhostAlarms).
        foreach (var item in reminders.Where(i => i.NotifyAt.HasValue))
        {
            var baseFireTime = CalculateNextFireTime(item);

            // The API returns every reminder regardless of its monitoring window — the UI filters
            // locally. Arming without that filter left ended reminders (a finished dosage, say)
            // firing daily forever while hidden from the list, and SweepGhostAlarms can't catch
            // them because the server still reports them as live. Test the day the alarm would
            // actually fire, not today: CalculateNextFireTime usually targets tomorrow.
            if (!item.IsWithinMonitoringWindow(DateOnly.FromDateTime(baseFireTime.ToLocalTime())))
            {
                CancelOutOfWindow(item.Id);

                continue;
            }

            var count = seenFireTimes.GetValueOrDefault(baseFireTime, 0);
            var adjustedFireTime = baseFireTime.AddSeconds(count * 30);
            seenFireTimes[baseFireTime] = count + 1;

            ScheduleItemAt(item, adjustedFireTime);
            armed++;
        }

        // Heartbeat — lets a miss-day be classified: an "armed count=N" row means alarms existed
        // that day; its absence means nothing was ever scheduled (app never opened / reboot).
        LogDiag($"event=armed surface=mobile count={armed} trigger={trigger}");
    }

    public void ScheduleItem(ReminderResponse item)
    {
        if (!item.NotifyAt.HasValue)
        {
            return;
        }

        ScheduleItemAt(item, CalculateNextFireTime(item));
    }

    /// <summary>
    /// Arms a reminder's alarm at a later time today, for the notification's "Later" button. It
    /// runs in a broadcast receiver, often in a process with no reminder list, so it takes what the
    /// notification carried.
    /// </summary>
    public void ArmLater(int todoItemId, string title, string? notes, DateTime untilUtc)
    {
        ScheduleItemAt(new ReminderResponse { Id = todoItemId, Title = title, Notes = notes }, untilUtc);
    }

    private void ScheduleItemAt(ReminderResponse item, DateTime fireTimeUtc)
    {
        _notificationService.CancelReminderAlarm(item.Id);

        var payload = new NotificationPayload
        {
            NotificationId = item.Id,
            TodoItemId = item.Id,
            AutoComplete = true
        };

        _notificationService.SendNotification(item.Title, item.Notes ?? string.Empty, fireTimeUtc, payload);

        bool changed;
        lock (_lock)
        {
            changed = !_activeAlarms.TryGetValue(item.Id, out var existing) || existing != fireTimeUtc;
            _activeAlarms[item.Id] = fireTimeUtc;
        }

        RememberScheduledId(item.Id);
        // Durable snapshot so a reboot can re-arm this alarm without credentials or network.
        ArmedAlarmStore.Upsert(new ArmedAlarm(item.Id, fireTimeUtc, item.Title, item.Notes));

        _logger.LogDebug("Scheduled reminder notification for item {ItemId} '{Title}' at {FireTime:HH:mm} UTC", item.Id, item.Title, fireTimeUtc);

        if (changed)
        {
            LogDiag($"event=scheduled itemId={item.Id} surface=mobile fireAtUtc={fireTimeUtc:o} notifyAt={item.NotifyAt?.ToString("HH:mm")} title=\"{item.Title}\"");
        }
    }

    /// <summary>
    /// Cancel any PendingIntent that was ever scheduled by this device but isn't in the live
    /// reminder set. Returns the count cancelled. Idempotent — re-running with the same liveIds
    /// is a no-op after the first call.
    ///
    /// This catches alarms scheduled by older builds (e.g., the removed tag-notification path
    /// with its 15-min nudge interval) that the current cancellation code never touches because
    /// it only cancels by current TodoItemId. Symptom: notifications firing ~15 min after a
    /// reminder was checked or deleted.
    /// </summary>
    public int SweepGhostAlarms(IReadOnlyCollection<int> liveIds)
    {
        int[] ghostIds;

        lock (_lock)
        {
            ghostIds = _everScheduledIds.Where(id => !liveIds.Contains(id)).ToArray();
        }

        if (ghostIds.Length == 0)
        {
            return 0;
        }

        foreach (var id in ghostIds)
        {
            _notificationService.CancelReminderAlarm(id);
            ArmedAlarmStore.Remove(id);
            LogDiag($"event=ghost-cancel itemId={id} surface=mobile reason=stale");
        }

        lock (_lock)
        {
            foreach (var id in ghostIds)
            {
                _everScheduledIds.Remove(id);
                _activeAlarms.Remove(id);
            }
            SaveEverScheduledIds();
        }

        return ghostIds.Length;
    }

    /// <summary>
    /// Drops the alarm for a reminder the server still reports as live but which is outside its
    /// monitoring window on the day it would fire. Emits one diagnostic row the first time by
    /// consuming the persistent ever-scheduled entry, so a restart doesn't re-log it and repeated
    /// page loads stay quiet. If the window later reopens, <see cref="ScheduleItemAt"/> re-adds it.
    /// </summary>
    private void CancelOutOfWindow(int todoItemId)
    {
        _notificationService.CancelReminderAlarm(todoItemId);
        ArmedAlarmStore.Remove(todoItemId);

        bool wasArmed;
        lock (_lock)
        {
            wasArmed = _everScheduledIds.Remove(todoItemId);
            _activeAlarms.Remove(todoItemId);

            if (wasArmed)
            {
                SaveEverScheduledIds();
            }
        }

        if (wasArmed)
        {
            LogDiag($"event=cancelled itemId={todoItemId} surface=mobile reason=out-of-window");
        }
    }

    public void CancelItem(int todoItemId)
    {
        _notificationService.CancelReminderAlarm(todoItemId);
        ArmedAlarmStore.Remove(todoItemId);

        bool removed;
        lock (_lock) { removed = _activeAlarms.Remove(todoItemId); }

        _logger.LogDebug("Cancelled reminder notification for item {ItemId}", todoItemId);

        if (removed)
        {
            LogDiag($"event=cancelled itemId={todoItemId} surface=mobile reason=explicit");
        }
    }

    public void DismissItem(int todoItemId)
    {
        _notificationService.DismissReminderNotification(todoItemId);
    }

    /// <summary>Called from <c>AlarmHandler.OnReceive</c> when the OS delivers a reminder alarm.</summary>
    public void LogFired(int todoItemId)
    {
        lock (_lock) { _activeAlarms.Remove(todoItemId); }
        ArmedAlarmStore.Remove(todoItemId);

        LogDiag($"event=fired itemId={todoItemId} surface=mobile firedAt={DateTime.UtcNow:o}");
    }

    private void LogDiag(string body)
    {
        // Local-first, durable, synchronous. The outbox (DiagnosticStore.FlushAsync) syncs to the
        // server later — so events survive Doze / app-kill that a fire-and-forget HTTP POST loses.
        _diag.Record("reminder-diag", body);
    }

    /// <summary>
    /// The next occurrence (UTC) to arm for a recurring reminder. Today's later time when the
    /// notification was moved (<see cref="LaterToday"/>). Otherwise today's <c>NotifyAt</c> when it is
    /// still upcoming and today's occurrence is not already done/skipped; otherwise tomorrow's.
    ///
    /// Reminders recur daily, so being done/skipped <em>today</em> must roll the alarm forward to
    /// tomorrow, not cancel it. The morning reminders were missed because the user only ever opens
    /// the app after their time — so today's occurrence is already past (or completed), and the alarm
    /// has to target tomorrow. The fire-time server check (<c>AlarmHandler</c>) still suppresses a
    /// fire if that day's occurrence turns out to be already handled.
    /// </summary>
    private static DateTime CalculateNextFireTime(ReminderResponse item)
    {
        if (!item.IsDone && !item.IsSkipped && LaterToday(item) is { } later)
        {
            return later;
        }

        var notifyAt = item.NotifyAt!.Value;

        var todayFireUtc = DateTime.SpecifyKind(DateTime.Today + notifyAt.ToTimeSpan(), DateTimeKind.Local).ToUniversalTime();

        if (todayFireUtc > DateTime.UtcNow && !item.IsDone && !item.IsSkipped)
        {
            return todayFireUtc;
        }

        return DateTime.SpecifyKind(DateTime.Today.AddDays(1) + notifyAt.ToTimeSpan(), DateTimeKind.Local).ToUniversalTime();
    }

    /// <summary>
    /// Today's notification moved to later, while that time is still ahead: a move the phone holds
    /// because the server couldn't be reached (newer than anything the server knows), else the
    /// server's <see cref="ReminderResponse.SnoozedUntil"/>. It replaces today's regular time.
    /// </summary>
    private static DateTime? LaterToday(ReminderResponse item)
    {
        var later = PendingSnoozeStore.Find(item.Id) ?? (item.SnoozedUntil is { } server ? AsUtc(server) : null);

        return later > DateTime.UtcNow ? later : null;
    }

    private static DateTime AsUtc(DateTime value)
        => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
