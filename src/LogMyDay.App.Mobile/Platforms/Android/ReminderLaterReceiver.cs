using Android.App;
using Android.Content;
using LogMyDay.App.Mobile.Services;
using LogMyDay.App.Mobile.Services.Diagnostics;
using LogMyDay.Shared.Interfaces;

namespace LogMyDay.App.Mobile.Platforms.Android;

/// <summary>
/// The "Later" button on a reminder notification. It moves the notification to later today without
/// opening the app: the phone re-arms the alarm at once, then tells the server. When the server
/// can't be reached the move stays on the phone (<see cref="PendingSnoozeStore"/>), so the alarm
/// still fires, and the Reminders page sends it on its next load.
/// </summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public class ReminderLaterReceiver : BroadcastReceiver
{
    public const string MinutesKey = "later_minutes";

    // Kept under the BroadcastReceiver.GoAsync budget (~10 s), as AlarmHandler's check is.
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(7);

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent == null || NotificationManagerService.BuildPayloadFromIntent(intent)?.TodoItemId is not int itemId)
        {
            return;
        }

        var title = intent.GetStringExtra(NotificationManagerService.TitleKey) ?? string.Empty;
        var message = intent.GetStringExtra(NotificationManagerService.MessageKey);
        var minutes = intent.GetIntExtra(MinutesKey, ReminderLaterSettings.DefaultMinutes);
        var untilUtc = DateTime.UtcNow.AddMinutes(minutes);

        if (!ReminderLaterSettings.IsLaterToday(untilUtc))
        {
            // Tapped too close to midnight: the notification stays, so it can still be marked done.
            DiagnosticStore.Instance?.Record("reminder-diag", $"event=later-refused itemId={itemId} reason=past-midnight surface=mobile");

            return;
        }

        var services = IPlatformApplication.Current?.Services;
        var manager = NotificationManagerService.Instance ?? new NotificationManagerService();
        var scheduler = ReminderNotificationScheduler.Instance
            ?? services?.GetService(typeof(ReminderNotificationScheduler)) as ReminderNotificationScheduler;

        if (scheduler == null)
        {
            // Without the scheduler the alarm can't be re-armed; leave the notification as it is.
            DiagnosticStore.Instance?.Record("reminder-diag", $"event=later-refused itemId={itemId} reason=no-scheduler surface=mobile");

            return;
        }

        // Pending first: the scheduler keeps a pending move armed, so a refresh that runs before the
        // server answers can't put the alarm back to tomorrow.
        PendingSnoozeStore.Upsert(new PendingSnooze(itemId, untilUtc));
        scheduler.ArmLater(itemId, title, message, untilUtc);
        manager.DismissReminderNotification(itemId);

        var pendingResult = GoAsync();
        _ = SendAsync(services, itemId, untilUtc, minutes, pendingResult);
    }

    private static async Task SendAsync(IServiceProvider? services, int itemId, DateTime untilUtc, int minutes, PendingResult? pendingResult)
    {
        string? failure;

        try
        {
            // A button tap can wake a process that never rendered the UI; restore the stored
            // session first, as AlarmHandler does.
            if (services?.GetService(typeof(IApiContext)) is IApiContext ctx)
            {
                await StoredSession.TryRestore(ctx).ConfigureAwait(false);
            }

            IReminderApi? api = null;
            try
            {
                api = (services?.GetService(typeof(IApiClientProvider)) as IApiClientProvider)?.Reminder;
            }
            catch (Exception)
            {
                // Not configured: no stored session. The move stays pending.
            }

            if (api == null)
            {
                failure = "no-session";
            }
            else
            {
                using var cts = new CancellationTokenSource(SendTimeout);
                failure = await ReminderLater.SendAsync(api, itemId, untilUtc, cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
        }

        try
        {
            DiagnosticStore.Instance?.Record("reminder-diag",
                $"event=later itemId={itemId} minutes={minutes} untilUtc={untilUtc:o} sent={(failure == null ? "yes" : failure)} surface=mobile");
        }
        finally
        {
            pendingResult?.Finish();
        }
    }
}
