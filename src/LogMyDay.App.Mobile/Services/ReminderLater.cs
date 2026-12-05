using System.Net;
using System.Text.Json;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Interfaces;
using Microsoft.Maui.Storage;
using Refit;

namespace LogMyDay.App.Mobile.Services;

/// <summary>How far the "Later" button on a reminder notification moves it; chosen in Settings.</summary>
public static class ReminderLaterSettings
{
    private const string Key = "reminder.later-minutes";

    public const int DefaultMinutes = 15;

    public static readonly IReadOnlyList<int> Choices = [15, 30, 60, 120];

    public static int Minutes
    {
        get
        {
            var minutes = Preferences.Get(Key, DefaultMinutes);

            return Choices.Contains(minutes) ? minutes : DefaultMinutes;
        }
        set => Preferences.Set(Key, Choices.Contains(value) ? value : DefaultMinutes);
    }

    /// <summary>"15 min", "1 h", "2 h".</summary>
    public static string Label(int minutes) => minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes} min";

    /// <summary>Whether <paramref name="untilUtc"/> is still today on this phone: a reminder moves to
    /// later today only, as the server requires.</summary>
    public static bool IsLaterToday(DateTime untilUtc)
        => untilUtc > DateTime.UtcNow && untilUtc.ToLocalTime().Date == DateTime.Today;
}

/// <summary>A move to later that the notification's button armed on the phone but couldn't send.</summary>
public sealed record PendingSnooze(int ItemId, DateTime UntilUtc);

/// <summary>
/// Moves the notification's "Later" button made while the server couldn't be reached. The scheduler
/// keeps arming them until they're sent, so a refresh from the server doesn't put the alarm back to
/// tomorrow; the Reminders page sends them on its next load. Kept in <see cref="Preferences"/>, as
/// <see cref="Diagnostics.ArmedAlarmStore"/> is, and dropped once their time has passed.
/// </summary>
public static class PendingSnoozeStore
{
    private const string Key = "reminder.pending-snoozes";
    private static readonly object Lock = new();

    public static IReadOnlyList<PendingSnooze> GetAll()
    {
        var raw = Preferences.Get(Key, string.Empty);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        try
        {
            var now = DateTime.UtcNow;

            return (JsonSerializer.Deserialize<List<PendingSnooze>>(raw) ?? []).Where(p => p.UntilUtc > now).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static DateTime? Find(int itemId) => GetAll().FirstOrDefault(p => p.ItemId == itemId)?.UntilUtc;

    public static void Upsert(PendingSnooze snooze)
    {
        lock (Lock)
        {
            var list = GetAll().Where(p => p.ItemId != snooze.ItemId).ToList();
            list.Add(snooze);
            Preferences.Set(Key, JsonSerializer.Serialize(list));
        }
    }

    public static void Remove(int itemId)
    {
        lock (Lock)
        {
            Preferences.Set(Key, JsonSerializer.Serialize(GetAll().Where(p => p.ItemId != itemId).ToList()));
        }
    }
}

/// <summary>Sends a move to later to the server, keeping it on the phone while the server can't be reached.</summary>
public static class ReminderLater
{
    /// <summary>
    /// Sends one move. Returns null when the server took it. A refusal (the reminder is done, skipped,
    /// gone, or the time is no longer later today) drops it, as there is nothing left to move. Any
    /// other failure keeps it pending for the next try.
    /// </summary>
    public static async Task<string?> SendAsync(IReminderApi api, int itemId, DateTime untilUtc, CancellationToken cancellationToken = default)
    {
        try
        {
            await api.SnoozeReminder(itemId, new ReminderSnoozeRequest { Until = untilUtc }).WaitAsync(cancellationToken);
            PendingSnoozeStore.Remove(itemId);

            return null;
        }
        catch (ApiException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict)
        {
            PendingSnoozeStore.Remove(itemId);

            return $"refused-{(int)ex.StatusCode}";
        }
        catch (ApiException ex)
        {
            PendingSnoozeStore.Upsert(new PendingSnooze(itemId, untilUtc));

            return $"http-{(int)ex.StatusCode}";
        }
        catch (Exception ex)
        {
            PendingSnoozeStore.Upsert(new PendingSnooze(itemId, untilUtc));

            return ex.GetType().Name;
        }
    }

    /// <summary>Sends the moves still pending on the phone; stops at the first that can't reach the server.</summary>
    public static async Task FlushPendingAsync(IReminderApi api)
    {
        foreach (var pending in PendingSnoozeStore.GetAll())
        {
            var failure = await SendAsync(api, pending.ItemId, pending.UntilUtc);
            if (failure != null && !failure.StartsWith("refused", StringComparison.Ordinal))
            {
                return;
            }
        }
    }
}
