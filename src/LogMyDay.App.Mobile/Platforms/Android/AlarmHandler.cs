using Android.App;
using Android.Content;
using LogMyDay.App.Mobile.Services;
using LogMyDay.App.Mobile.Services.Diagnostics;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Interfaces;

namespace LogMyDay.App.Mobile.Platforms.Android;

[BroadcastReceiver(Enabled = true, Label = "Local Notifications Broadcast Receiver")]
public class AlarmHandler : BroadcastReceiver
{
    // How long the fire-time server check may take before we give up and show anyway.
    // Kept under the BroadcastReceiver.GoAsync budget (~10s), but generous enough for the cold
    // path this check normally runs on: process start, keystore read, then a TLS handshake over a
    // radio that was asleep. At 4s that routinely timed out and fell through to fail-open.
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(7);

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Extras == null)
        {
            return;
        }

        string? title = intent.GetStringExtra(NotificationManagerService.TitleKey);
        string? message = intent.GetStringExtra(NotificationManagerService.MessageKey);

        if (title == null || message == null)
        {
            return;
        }

        NotificationManagerService manager = NotificationManagerService.Instance ?? new NotificationManagerService();
        var payload = NotificationManagerService.BuildPayloadFromIntent(intent);

        // A to-do's "Remind me at": check the to-do, show it if still open, and arm its next ring.
        if (payload?.TodoId is int todoId)
        {
            var fired = TodoNotificationScheduler.TakeFired(todoId);
            DiagnosticStore.Instance?.Record("reminder-diag", $"event=fired kind=todo itemId={todoId} surface=mobile firedAt={DateTime.UtcNow:o}");
            var todoResult = GoAsync();
            _ = VerifyTodoAndShowAsync(manager, title, message, payload, todoId, fired, todoResult);

            return;
        }

        // Non-reminder notifications have no server-side completion state — show immediately.
        if (payload?.TodoItemId is not int todoItemId)
        {
            manager.Show(title, message, payload);

            return;
        }

        // Reminder alarm: record the fire, then verify the reminder is still active for today before
        // surfacing it. This catches the cross-surface case (completed in the web app) where the local
        // alarm was never cancelled. GoAsync keeps the process alive for the async server check.
        ReminderNotificationScheduler.Instance?.LogFired(todoItemId);

        var pendingResult = GoAsync();
        _ = VerifyAndShowAsync(manager, title, message, payload, todoItemId, pendingResult);
    }

    /// <summary>
    /// Asks the server whether the reminder is still active today; suppresses the notification when it
    /// is done/skipped/absent. Fail-open: any error, timeout, or missing session shows the notification,
    /// so a flaky check can never hide a legitimate reminder. Mirrors the cancel predicate used by
    /// <see cref="ReminderNotificationScheduler.ScheduleAll"/> so fire-time behavior equals a reconcile.
    /// </summary>
    private static async Task VerifyAndShowAsync(
        NotificationManagerService manager,
        string title,
        string message,
        NotificationPayload payload,
        int todoItemId,
        BroadcastReceiver.PendingResult? pendingResult)
    {
        var show = true; // fail-open default
        string? suppressReason = null;
        string? failReason = null;
        var rearmedLater = false;

        try
        {
            var services = Microsoft.Maui.IPlatformApplication.Current?.Services;
            var provider = services?.GetService(typeof(IApiClientProvider)) as IApiClientProvider;

            if (provider == null)
            {
                failReason = "no-services";
            }
            else
            {
                // An alarm usually wakes a process that never rendered the UI, so nothing has
                // configured ApiContext and every client throws. Restore the stored session first
                // — without it this check always fails open, which is why reminders completed on
                // the web still fired here.
                var restored = false;
                if (services?.GetService(typeof(IApiContext)) is IApiContext ctx)
                {
                    restored = await StoredSession.TryRestore(ctx).ConfigureAwait(false);
                }

                IReminderApi? api = null;
                try
                {
                    api = provider.Reminder;
                }
                catch (Exception)
                {
                    failReason = restored ? "not-configured" : "no-stored-session";
                }

                if (api != null)
                {
                    using var cts = new CancellationTokenSource(CheckTimeout);
                    var today = DateTime.Now.ToString("yyyy-MM-dd");
                    var reminders = await api.GetReminders(today).WaitAsync(cts.Token).ConfigureAwait(false);
                    var item = reminders?.FirstOrDefault(r => r.Id == todoItemId);

                    if (item == null)
                    {
                        show = false;
                        suppressReason = "absent";
                    }
                    else if (item.IsDone || item.IsSkipped)
                    {
                        show = false;
                        suppressReason = item.IsDone ? "done" : "skipped";
                    }
                    else if (!item.IsWithinMonitoringWindow(DateOnly.FromDateTime(DateTime.Now)))
                    {
                        // The API reports reminders outside their monitoring window as live, so
                        // "present and not done" is not enough to justify showing one.
                        show = false;
                        suppressReason = "out-of-window";
                    }
                    else if (item.SnoozedUntil is { } later && later.ToUniversalTime() > DateTime.UtcNow.AddMinutes(1)
                             && ResolveScheduler(services) is { } scheduler)
                    {
                        // Moved to later today elsewhere (the web, MCP, another phone) after this
                        // alarm was armed: arm it for then instead of showing it now.
                        scheduler.ScheduleItem(item);
                        rearmedLater = true;
                        show = false;
                        suppressReason = "moved-later";
                    }
                    else
                    {
                        // Title/notes were snapshotted into the intent when the alarm was armed —
                        // a day earlier, or much longer if the app was never reopened. Renaming a
                        // reminder (a changed dosage) would otherwise keep firing the old text.
                        title = item.Title;
                        message = item.Notes ?? string.Empty;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Fail-open — never hide a legitimate reminder because the check failed.
            failReason = ex.GetType().Name;
            show = true;
        }

        try
        {
            if (show)
            {
                if (failReason != null)
                {
                    DiagnosticStore.Instance?.Record("reminder-diag",
                        $"event=fire-check-failed itemId={todoItemId} reason={failReason} surface=mobile");
                }

                manager.Show(title, message, payload);
            }
            else
            {
                DiagnosticStore.Instance?.Record("reminder-diag",
                    $"event=fire-suppressed itemId={todoItemId} reason={suppressReason} surface=mobile");

                // Drop the now-stale local alarm/snapshot so it can't fire again, unless it was
                // just armed for its later time.
                if (!rearmedLater)
                {
                    ReminderNotificationScheduler.Instance?.CancelItem(todoItemId);
                }
            }
        }
        finally
        {
            pendingResult?.Finish();
        }
    }

    /// <summary>
    /// Shows a to-do's notification when the to-do is still open today, and arms its next ring from
    /// what the server says (none for a one-time to-do that is done, or one that is gone). Fail-open
    /// like the reminders: when the check fails, the notification shows and the next ring is armed a
    /// day after this one.
    /// </summary>
    private static async Task VerifyTodoAndShowAsync(
        NotificationManagerService manager,
        string title,
        string message,
        NotificationPayload payload,
        int todoId,
        ArmedAlarm? fired,
        BroadcastReceiver.PendingResult? pendingResult)
    {
        var show = true;
        string? suppressReason = null;
        string? failReason = null;
        TodoItemResponse? item = null;
        var checkedOnServer = false;
        var services = Microsoft.Maui.IPlatformApplication.Current?.Services;

        try
        {
            var provider = services?.GetService(typeof(IApiClientProvider)) as IApiClientProvider;
            if (provider == null)
            {
                failReason = "no-services";
            }
            else
            {
                var restored = false;
                if (services?.GetService(typeof(IApiContext)) is IApiContext ctx)
                {
                    restored = await StoredSession.TryRestore(ctx).ConfigureAwait(false);
                }

                ITodoApi? api = null;
                try
                {
                    api = provider.Todo;
                }
                catch (Exception)
                {
                    failReason = restored ? "not-configured" : "no-stored-session";
                }

                if (api != null)
                {
                    using var cts = new CancellationTokenSource(CheckTimeout);
                    var today = DateTime.Now.ToString("yyyy-MM-dd");
                    var lists = await api.GetTodoLists(today).WaitAsync(cts.Token).ConfigureAwait(false);
                    item = lists?.SelectMany(l => l.Items).FirstOrDefault(i => i.Id == todoId);
                    checkedOnServer = true;

                    if (item == null || item.NotifyAt == null)
                    {
                        show = false;
                        suppressReason = item == null ? "absent" : "no-time";
                    }
                    else if (item.IsDone || item.IsSkipped)
                    {
                        show = false;
                        suppressReason = item.IsDone ? "done" : "skipped";
                    }
                    else if (item.StartDate is { } start && start.Date > DateTime.Today)
                    {
                        show = false;
                        suppressReason = "not-started";
                    }
                    else
                    {
                        title = TodoNotificationScheduler.NotificationTitle(item.Title);
                        message = item.Notes ?? string.Empty;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            failReason = ex.GetType().Name;
            show = true;
        }

        try
        {
            if (show)
            {
                if (failReason != null)
                {
                    DiagnosticStore.Instance?.Record("reminder-diag",
                        $"event=fire-check-failed kind=todo itemId={todoId} reason={failReason} surface=mobile");
                }

                manager.Show(title, message, payload);
            }
            else
            {
                DiagnosticStore.Instance?.Record("reminder-diag",
                    $"event=fire-suppressed kind=todo itemId={todoId} reason={suppressReason} surface=mobile");
            }

            var scheduler = TodoNotificationScheduler.Instance
                ?? services?.GetService(typeof(TodoNotificationScheduler)) as TodoNotificationScheduler;
            if (scheduler != null)
            {
                if (checkedOnServer)
                {
                    if (item != null)
                    {
                        scheduler.ScheduleNext(item);
                    }
                    else
                    {
                        scheduler.Cancel(todoId, "absent");
                    }
                }
                else if (fired != null)
                {
                    scheduler.Arm(todoId, fired.Title, fired.Notes, fired.FireAtUtc.AddDays(1));
                }
            }
        }
        finally
        {
            pendingResult?.Finish();
        }
    }

    // The scheduler is a DI singleton; a process woken for the alarm may not have created it yet.
    private static ReminderNotificationScheduler? ResolveScheduler(IServiceProvider? services)
        => ReminderNotificationScheduler.Instance
           ?? services?.GetService(typeof(ReminderNotificationScheduler)) as ReminderNotificationScheduler;
}
