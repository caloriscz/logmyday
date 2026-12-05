using System.Net;
using System.Text.Json;
using LogMyDay.Mcp.Infrastructure;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Interfaces;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Refit;

namespace LogMyDay.Api.IntegrationTests;

/// <summary>
/// Moving today's notification of a reminder to later, over REST and MCP. The seeded users keep the
/// default time zone, Europe/Vienna.
/// </summary>
public class ReminderSnoozeTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public ReminderSnoozeTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    // "Later today" doesn't exist in the last minutes of the user's day, so the tests make no claim then.
    private static bool NearUsersMidnight()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).TimeOfDay > new TimeSpan(23, 30, 0);
    }

    private HttpClient Http(string token)
    {
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        return http;
    }

    private static JsonElement Ok(CallToolResult result)
    {
        Assert.NotEqual(true, result.IsError);

        return McpTestClient.Json(result);
    }

    private static string ErrorCode(CallToolResult result)
    {
        Assert.True(result.IsError, "expected an error result");

        return McpTestClient.Json(result).GetProperty("code").GetString()!;
    }

    private static bool HasSnooze(JsonElement reminder)
        => reminder.TryGetProperty("snoozedUntil", out var value) && value.ValueKind != JsonValueKind.Null;

    [Fact]
    public async Task Snooze_OverRest_IsListedUntilCompleted_AndRefusesTomorrow()
    {
        if (NearUsersMidnight())
        {
            return;
        }

        var api = RestService.For<IReminderApi>(Http(CustomWebApplicationFactory.ReadWriteKeyToken));
        var created = await api.CreateReminder(new ReminderRequest { Title = Unique("Pill"), NotifyAt = new TimeOnly(8, 0) });
        var until = DateTime.UtcNow.AddMinutes(20);

        var snoozed = await api.SnoozeReminder(created.Id, new ReminderSnoozeRequest { Until = until });

        Assert.Equal(until, snoozed.SnoozedUntil!.Value.ToUniversalTime(), TimeSpan.FromMilliseconds(1));
        Assert.NotNull((await api.GetReminders()).Single(r => r.Id == created.Id).SnoozedUntil);

        var tomorrow = await Assert.ThrowsAnyAsync<ApiException>(() => api.SnoozeReminder(created.Id, new ReminderSnoozeRequest { Until = DateTime.UtcNow.AddDays(1) }));
        Assert.Equal(HttpStatusCode.BadRequest, tomorrow.StatusCode);

        await api.CompleteReminder(created.Id, new ReminderCompleteRequest { DoneAt = DateTime.UtcNow });

        Assert.Null((await api.GetReminders()).Single(r => r.Id == created.Id).SnoozedUntil);
        var done = await Assert.ThrowsAnyAsync<ApiException>(() => api.SnoozeReminder(created.Id, new ReminderSnoozeRequest { Until = DateTime.UtcNow.AddMinutes(20) }));
        Assert.Equal(HttpStatusCode.Conflict, done.StatusCode);
    }

    [Fact]
    public async Task Snooze_WithAReadOnlyKey_IsForbidden()
    {
        var writer = RestService.For<IReminderApi>(Http(CustomWebApplicationFactory.ReadWriteKeyToken));
        var created = await writer.CreateReminder(new ReminderRequest { Title = Unique("Pill"), NotifyAt = new TimeOnly(8, 0) });
        var reader = RestService.For<IReminderApi>(Http(CustomWebApplicationFactory.ReadOnlyKeyToken));

        var refused = await Assert.ThrowsAnyAsync<ApiException>(() => reader.SnoozeReminder(created.Id, new ReminderSnoozeRequest { Until = DateTime.UtcNow.AddMinutes(20) }));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task SnoozeTool_MovesTheNotification_AndSkipClearsIt()
    {
        if (NearUsersMidnight())
        {
            return;
        }

        await using var client = await McpTestClient.ConnectAsync(_factory, CustomWebApplicationFactory.ReadWriteKeyToken);
        var id = Ok(await client.CallAsync("create_reminder", new { title = Unique("Pill"), notifyAt = "08:00" })).GetProperty("id").GetInt32();

        Assert.Equal(McpErrorMapper.Invalid, ErrorCode(await client.CallAsync("snooze_reminder", new { reminderId = id })));
        Assert.Equal(McpErrorMapper.Invalid, ErrorCode(await client.CallAsync("snooze_reminder", new { reminderId = id, minutes = 10, until = "23:59" })));
        Assert.Equal(McpErrorMapper.Invalid, ErrorCode(await client.CallAsync("snooze_reminder", new { reminderId = id, minutes = 0 })));

        var snoozed = Ok(await client.CallAsync("snooze_reminder", new { reminderId = id, minutes = 20 }));
        Assert.True(HasSnooze(snoozed));
        Assert.True(HasSnooze(Ok(await client.CallAsync("get_reminder", new { reminderId = id }))));

        var skipped = Ok(await client.CallAsync("skip_reminder", new { reminderId = id }));
        Assert.False(HasSnooze(skipped));
        Assert.Equal(McpErrorMapper.Invalid, ErrorCode(await client.CallAsync("snooze_reminder", new { reminderId = id, minutes = 20 })));
    }
}
