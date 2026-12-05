using LogMyDay.Api.Application.Services;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Api.Infrastructure.Repositories;
using LogMyDay.Domain.Entities;
using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogMyDay.Api.Tests;

public class ReminderServiceTests
{
    private static (ReminderService service, LogMyDayDbContext context, Guid userId) CreateService(string dbName)
    {
        var options = new DbContextOptionsBuilder<LogMyDayDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        var context = new LogMyDayDbContext(options);

        var userId = Guid.NewGuid();
        TestPlatform.For(context).Users.Add(new User
        {
            Id = userId,
            Email = "t@t",
            PasswordHash = "x",
            TimeZone = "UTC",
            Culture = "en-US"
        });
        context.SaveChanges();

        var activityService = new ActivityService(
            context, TestPlatform.Users(context),
            new ActivityRepository(context),
            new EventLogService(context, NullLogger<EventLogService>.Instance),
            new TagDayLockService(context));

        var service = new ReminderService(
            context, TestPlatform.Users(context),
            activityService,
            new EventLogService(context, NullLogger<EventLogService>.Instance),
            NullLogger<ReminderService>.Instance);

        return (service, context, userId);
    }

    private static async Task<int> AddDailyReminder(LogMyDayDbContext context, Guid userId)
    {
        var reminder = new Reminder { UserId = userId, Title = "Pill", RecurrenceType = RecurrenceType.Daily };
        context.Reminders.Add(reminder);
        await context.SaveChangesAsync();

        return reminder.Id;
    }

    private static async Task<int> AddTag(LogMyDayDbContext context, Guid userId, int inputTypeId)
    {
        var tag = new Tag { TagName = "T", UserId = userId, InputTypeId = inputTypeId };
        context.Tags.Add(tag);
        await context.SaveChangesAsync();

        return tag.Id;
    }

    private static async Task<int> AddDailyReminderWithTag(LogMyDayDbContext context, Guid userId, int tagId)
    {
        var reminder = new Reminder { UserId = userId, Title = "Pill", RecurrenceType = RecurrenceType.Daily, CompletionTagId = tagId };
        context.Reminders.Add(reminder);
        await context.SaveChangesAsync();

        return reminder.Id;
    }

    [Fact]
    public async Task Skip_TwoDifferentDays_BothRemainSkippedIndependently()
    {
        var (service, context, userId) = CreateService(nameof(Skip_TwoDifferentDays_BothRemainSkippedIndependently));
        var id = await AddDailyReminder(context, userId);

        var dayA = new DateOnly(2026, 6, 1);
        var dayB = new DateOnly(2026, 6, 3);

        await service.Skip(id, userId, dayA);
        await service.Skip(id, userId, dayB);

        var onA = (await service.GetAll(userId, dayA)).Single();
        var onB = (await service.GetAll(userId, dayB)).Single();
        var onBetween = (await service.GetAll(userId, new DateOnly(2026, 6, 2))).Single();

        Assert.True(onA.IsSkipped);
        Assert.True(onB.IsSkipped);
        Assert.False(onBetween.IsSkipped);
    }

    [Fact]
    public async Task Complete_Today_DoesNotMarkPastDayDone()
    {
        var (service, context, userId) = CreateService(nameof(Complete_Today_DoesNotMarkPastDayDone));
        var id = await AddDailyReminder(context, userId);

        var today = new DateOnly(2026, 6, 6);
        var yesterday = new DateOnly(2026, 6, 5);

        await service.Complete(id, new ReminderCompleteRequest
        {
            DoneAt = new DateTime(2026, 6, 6, 12, 0, 0, DateTimeKind.Utc)
        }, userId);

        var onToday = (await service.GetAll(userId, today)).Single();
        var onYesterday = (await service.GetAll(userId, yesterday)).Single();

        Assert.True(onToday.IsDone);
        Assert.False(onYesterday.IsDone);
    }

    [Fact]
    public async Task SkipUnskipSkip_SameDay_EndsSkipped()
    {
        var (service, context, userId) = CreateService(nameof(SkipUnskipSkip_SameDay_EndsSkipped));
        var id = await AddDailyReminder(context, userId);
        var day = new DateOnly(2026, 6, 4);

        await service.Skip(id, userId, day);
        await service.Unskip(id, userId, day);
        Assert.False((await service.GetAll(userId, day)).Single().IsSkipped);

        await service.Skip(id, userId, day);
        Assert.True((await service.GetAll(userId, day)).Single().IsSkipped);
    }

    [Fact]
    public async Task Write_PrunesRowsOutsideMonitoringWindow_KeepsRecentAndCurrent()
    {
        var (service, context, userId) = CreateService(nameof(Write_PrunesRowsOutsideMonitoringWindow_KeepsRecentAndCurrent));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var reminder = new Reminder { UserId = userId, Title = "Pill", RecurrenceType = RecurrenceType.Daily, MonitorFromDate = today.AddDays(-7) };
        context.Reminders.Add(reminder);
        await context.SaveChangesAsync();

        context.ReminderDays.AddRange(
            new ReminderDay { ReminderId = reminder.Id, UserId = userId, Date = today.AddDays(-100), IsSkipped = true },
            new ReminderDay { ReminderId = reminder.Id, UserId = userId, Date = today.AddDays(-3), IsSkipped = true });
        await context.SaveChangesAsync();

        // Any write action prunes this reminder's aged-out rows.
        await service.Skip(reminder.Id, userId, today);

        var remaining = context.ReminderDays
            .Where(d => d.ReminderId == reminder.Id)
            .Select(d => d.Date)
            .ToList();

        Assert.DoesNotContain(today.AddDays(-100), remaining); // before MonitorFromDate
        Assert.Contains(today.AddDays(-3), remaining);         // within window
        Assert.Contains(today, remaining);                     // current period kept
    }

    [Fact]
    public async Task Skip_NumericCompletionTag_LogsZeroActivity()
    {
        var (service, context, userId) = CreateService(nameof(Skip_NumericCompletionTag_LogsZeroActivity));
        var tagId = await AddTag(context, userId, 1); // Integer
        var id = await AddDailyReminderWithTag(context, userId, tagId);

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        var activity = context.Activities.Single(a => a.TagId == tagId && a.UserId == userId);
        Assert.Equal("0", activity.Description);
    }

    [Fact]
    public async Task Skip_BooleanCompletionTag_LogsFalseActivity()
    {
        var (service, context, userId) = CreateService(nameof(Skip_BooleanCompletionTag_LogsFalseActivity));
        var tagId = await AddTag(context, userId, 3); // Boolean
        var id = await AddDailyReminderWithTag(context, userId, tagId);

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        var activity = context.Activities.Single(a => a.TagId == tagId && a.UserId == userId);
        Assert.Equal("false", activity.Description);
    }

    [Fact]
    public async Task Skip_StringCompletionTag_LogsEmptyActivity()
    {
        var (service, context, userId) = CreateService(nameof(Skip_StringCompletionTag_LogsEmptyActivity));
        var tagId = await AddTag(context, userId, 2); // String
        var id = await AddDailyReminderWithTag(context, userId, tagId);

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        var activity = context.Activities.Single(a => a.TagId == tagId && a.UserId == userId);
        Assert.Null(activity.Description);
    }

    [Fact]
    public async Task Skip_SameDayTwice_LogsOneZeroRow()
    {
        var (service, context, userId) = CreateService(nameof(Skip_SameDayTwice_LogsOneZeroRow));
        var tagId = await AddTag(context, userId, 1); // Integer
        var id = await AddDailyReminderWithTag(context, userId, tagId);

        var day = new DateOnly(2026, 6, 10);
        await service.Skip(id, userId, day);
        await service.Skip(id, userId, day);

        Assert.Equal(1, context.Activities.Count(a => a.TagId == tagId && a.UserId == userId));
    }

    [Fact]
    public async Task Skip_TaglessReminder_LogsNoActivity()
    {
        var (service, context, userId) = CreateService(nameof(Skip_TaglessReminder_LogsNoActivity));
        var id = await AddDailyReminder(context, userId);

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        Assert.Empty(context.Activities);
    }

    [Fact]
    public async Task Create_NoneRecurrence_IsCoercedToDaily()
    {
        var (service, context, userId) = CreateService(nameof(Create_NoneRecurrence_IsCoercedToDaily));

        var created = await service.Create(new ReminderRequest
        {
            Title = "Pill",
            RecurrenceType = RecurrenceType.None
        }, userId);

        Assert.Equal(RecurrenceType.Daily, created.RecurrenceType);
        var stored = await context.Reminders.FindAsync(created.Id);
        Assert.Equal(RecurrenceType.Daily, stored!.RecurrenceType);
    }

    private static async Task SetTimeZone(LogMyDayDbContext context, Guid userId, string timeZone)
    {
        var user = await TestPlatform.For(context).Users.SingleAsync(u => u.Id == userId);
        user.TimeZone = timeZone;
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Complete_AutoLogsActivityInUserLocalTime()
    {
        var (service, context, userId) = CreateService(nameof(Complete_AutoLogsActivityInUserLocalTime));
        await SetTimeZone(context, userId, "Europe/Prague");
        var tagId = await AddTag(context, userId, inputTypeId: 1);
        var reminderId = await AddDailyReminderWithTag(context, userId, tagId);

        // 22:30 UTC on 1 July is 00:30 on 2 July in Prague (UTC+2).
        await service.Complete(reminderId, new ReminderCompleteRequest
        {
            DoneAt = new DateTime(2026, 7, 1, 22, 30, 0, DateTimeKind.Utc),
            CompletionValue = "1"
        }, userId);

        var activity = await context.Activities.SingleAsync(a => a.TagId == tagId);
        Assert.Equal(new DateTime(2026, 7, 2, 0, 30, 0), activity.DateStarted);
    }

    [Fact]
    public async Task Complete_ResetIfExists_ReplacesWithinTheLocalDay()
    {
        var (service, context, userId) = CreateService(nameof(Complete_ResetIfExists_ReplacesWithinTheLocalDay));
        await SetTimeZone(context, userId, "Europe/Prague");
        var tagId = await AddTag(context, userId, inputTypeId: 1);
        var reminderId = await AddDailyReminderWithTag(context, userId, tagId);
        var reminder = await context.Reminders.FindAsync(reminderId);
        reminder!.AutoLogMode = AutoLogMode.ResetIfExists;
        await context.SaveChangesAsync();

        // Both are 2 July in Prague, although the first is still 1 July in UTC.
        await service.Complete(reminderId, new ReminderCompleteRequest { DoneAt = new DateTime(2026, 7, 1, 22, 30, 0, DateTimeKind.Utc), CompletionValue = "1" }, userId);
        await service.Complete(reminderId, new ReminderCompleteRequest { DoneAt = new DateTime(2026, 7, 2, 6, 0, 0, DateTimeKind.Utc), CompletionValue = "2" }, userId);

        var activity = await context.Activities.SingleAsync(a => a.TagId == tagId);
        Assert.Equal(new DateTime(2026, 7, 2, 8, 0, 0), activity.DateStarted);
        Assert.Equal("2", activity.Description);
    }

    [Fact]
    public async Task Skip_LogsZeroRowAtLocalNoon()
    {
        var (service, context, userId) = CreateService(nameof(Skip_LogsZeroRowAtLocalNoon));
        await SetTimeZone(context, userId, "Europe/Prague");
        var tagId = await AddTag(context, userId, inputTypeId: 1);
        var reminderId = await AddDailyReminderWithTag(context, userId, tagId);

        await service.Skip(reminderId, userId, new DateOnly(2026, 7, 2));

        var activity = await context.Activities.SingleAsync(a => a.TagId == tagId);
        Assert.Equal(new DateTime(2026, 7, 2, 12, 0, 0), activity.DateStarted);
    }

    [Fact]
    public async Task Create_WithAnotherUsersCompletionTag_ThrowsNotFound()
    {
        var (service, context, userId) = CreateService(nameof(Create_WithAnotherUsersCompletionTag_ThrowsNotFound));
        var foreignTagId = await AddTag(context, Guid.NewGuid(), inputTypeId: 1);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.Create(new ReminderRequest { Title = "Pill", CompletionTagId = foreignTagId }, userId));
        Assert.False(await context.Reminders.AnyAsync());
    }

    [Fact]
    public async Task Update_ToAnotherUsersCompletionTag_ThrowsNotFound()
    {
        var (service, context, userId) = CreateService(nameof(Update_ToAnotherUsersCompletionTag_ThrowsNotFound));
        var ownTagId = await AddTag(context, userId, inputTypeId: 1);
        var foreignTagId = await AddTag(context, Guid.NewGuid(), inputTypeId: 1);
        var reminderId = await AddDailyReminderWithTag(context, userId, ownTagId);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.Update(reminderId, new ReminderRequest { Title = "Pill", CompletionTagId = foreignTagId }, userId));

        context.ChangeTracker.Clear();
        var stored = await context.Reminders.FindAsync(reminderId);
        Assert.Equal(ownTagId, stored!.CompletionTagId);
    }

    [Fact]
    public async Task Skip_DayWithAValue_LogsNoZeroRow()
    {
        var (service, context, userId) = CreateService(nameof(Skip_DayWithAValue_LogsNoZeroRow));
        var tagId = await AddTag(context, userId, inputTypeId: 3); // Boolean
        var id = await AddDailyReminderWithTag(context, userId, tagId);
        context.Activities.Add(new Activity { UserId = userId, TagId = tagId, DateStarted = new DateTime(2026, 6, 10, 9, 0, 0), DateCreated = DateTime.UtcNow, Description = "true" });
        await context.SaveChangesAsync();

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        var only = await context.Activities.SingleAsync(a => a.TagId == tagId);
        Assert.Equal("true", only.Description);
    }

    [Fact]
    public async Task Skip_LockedDay_LogsNoZeroRowAndDoesNotThrow()
    {
        var (service, context, userId) = CreateService(nameof(Skip_LockedDay_LogsNoZeroRowAndDoesNotThrow));
        var tagId = await AddTag(context, userId, inputTypeId: 1);
        var id = await AddDailyReminderWithTag(context, userId, tagId);
        context.TagDayLocks.Add(new TagDayLock { UserId = userId, TagId = tagId, Date = new DateOnly(2026, 6, 10), IsLocked = true, SetAt = DateTime.UtcNow });
        await context.SaveChangesAsync();

        await service.Skip(id, userId, new DateOnly(2026, 6, 10));

        Assert.False(await context.Activities.AnyAsync(a => a.TagId == tagId));
    }

    [Fact]
    public async Task Complete_ResetIfExists_RespectsMax()
    {
        var (service, context, userId) = CreateService(nameof(Complete_ResetIfExists_RespectsMax));
        var tag = new Tag { TagName = "Dose", UserId = userId, InputTypeId = 1, MaxValue = 5 };
        context.Tags.Add(tag);
        await context.SaveChangesAsync();
        var reminderId = await AddDailyReminderWithTag(context, userId, tag.Id);
        var reminder = await context.Reminders.FindAsync(reminderId);
        reminder!.AutoLogMode = AutoLogMode.ResetIfExists;
        await context.SaveChangesAsync();

        await service.Complete(reminderId, new ReminderCompleteRequest { DoneAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc), CompletionValue = "2" }, userId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.Complete(reminderId, new ReminderCompleteRequest { DoneAt = new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc), CompletionValue = "9" }, userId));
    }

    // "Later today" needs room before local midnight whenever the tests run: give the user a time
    // zone where it is around midday now.
    private static async Task<int> AddSnoozableReminder(LogMyDayDbContext context, Guid userId)
    {
        var midday = TimeZoneInfo.GetSystemTimeZones()
            .First(z => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, z).Hour is >= 10 and < 14);
        await SetTimeZone(context, userId, midday.Id);

        var reminder = new Reminder { UserId = userId, Title = "Pill", RecurrenceType = RecurrenceType.Daily, NotifyAt = new TimeOnly(8, 0) };
        context.Reminders.Add(reminder);
        await context.SaveChangesAsync();

        return reminder.Id;
    }

    [Fact]
    public async Task Snooze_LaterToday_IsReportedUntilCompleted()
    {
        var (service, context, userId) = CreateService(nameof(Snooze_LaterToday_IsReportedUntilCompleted));
        var id = await AddSnoozableReminder(context, userId);
        var until = DateTime.UtcNow.AddMinutes(30);

        var snoozed = await service.Snooze(id, until, userId);

        Assert.Equal(until, snoozed.SnoozedUntil);
        Assert.Equal(DateTimeKind.Utc, snoozed.SnoozedUntil!.Value.Kind);
        Assert.Equal(until, (await service.GetAll(userId)).Single().SnoozedUntil);
        Assert.Contains(await context.EventLogs.Select(e => e.Message).ToListAsync(), m => m.Contains("'Pill' moved to"));

        await service.Complete(id, new ReminderCompleteRequest { DoneAt = DateTime.UtcNow }, userId);

        Assert.Null((await service.GetAll(userId)).Single().SnoozedUntil);
        Assert.Null((await context.ReminderDays.SingleAsync(d => d.ReminderId == id)).SnoozedUntil);
    }

    [Fact]
    public async Task Snooze_AgainReplacesTheTime_AndSkipClearsIt()
    {
        var (service, context, userId) = CreateService(nameof(Snooze_AgainReplacesTheTime_AndSkipClearsIt));
        var id = await AddSnoozableReminder(context, userId);
        var later = DateTime.UtcNow.AddHours(1);

        await service.Snooze(id, DateTime.UtcNow.AddMinutes(15), userId);
        var moved = await service.Snooze(id, later, userId);

        Assert.Equal(later, moved.SnoozedUntil);
        Assert.Equal(1, await context.ReminderDays.CountAsync(d => d.ReminderId == id));

        var skipped = await service.Skip(id, userId);

        Assert.Null(skipped.SnoozedUntil);
        Assert.Null((await service.GetAll(userId)).Single().SnoozedUntil);
    }

    [Fact]
    public async Task Snooze_RejectsAPastTime_Tomorrow_AndAReminderWithoutNotificationTime()
    {
        var (service, context, userId) = CreateService(nameof(Snooze_RejectsAPastTime_Tomorrow_AndAReminderWithoutNotificationTime));
        var id = await AddSnoozableReminder(context, userId);
        var silent = new Reminder { UserId = userId, Title = "No time", RecurrenceType = RecurrenceType.Daily };
        context.Reminders.Add(silent);
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => service.Snooze(id, DateTime.UtcNow.AddMinutes(-1), userId));
        await Assert.ThrowsAsync<ArgumentException>(() => service.Snooze(id, DateTime.UtcNow.AddHours(16), userId));
        await Assert.ThrowsAsync<ArgumentException>(() => service.Snooze(silent.Id, DateTime.UtcNow.AddMinutes(30), userId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.Snooze(id, DateTime.UtcNow.AddMinutes(30), Guid.NewGuid()));
        Assert.False(await context.ReminderDays.AnyAsync());
    }

    [Fact]
    public async Task Snooze_DoneToday_IsRefused()
    {
        var (service, context, userId) = CreateService(nameof(Snooze_DoneToday_IsRefused));
        var id = await AddSnoozableReminder(context, userId);
        await service.Complete(id, new ReminderCompleteRequest { DoneAt = DateTime.UtcNow }, userId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.Snooze(id, DateTime.UtcNow.AddMinutes(30), userId));
    }

    [Fact]
    public async Task GetAll_SnoozeThatHasPassed_IsNotReported()
    {
        var (service, context, userId) = CreateService(nameof(GetAll_SnoozeThatHasPassed_IsNotReported));
        var id = await AddSnoozableReminder(context, userId);
        await service.Snooze(id, DateTime.UtcNow.AddMinutes(30), userId);

        var day = await context.ReminderDays.SingleAsync(d => d.ReminderId == id);
        day.SnoozedUntil = DateTime.UtcNow.AddMinutes(-1);
        await context.SaveChangesAsync();

        Assert.Null((await service.GetAll(userId)).Single().SnoozedUntil);
    }

    [Fact]
    public async Task Snooze_RoundTripsOnSqlite_AsUtc()
    {
        // SQLite keeps a DateTime as text and reads it back without a kind; the response must still
        // carry UTC. Migrate applies the user-data migrations, the snooze column's included.
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var context = new LogMyDayDbContext(new DbContextOptionsBuilder<LogMyDayDbContext>().UseSqlite(connection).Options);
        await context.Database.MigrateAsync();

        var userId = Guid.NewGuid();
        TestPlatform.For(context).Users.Add(new User { Id = userId, Email = "t@t", PasswordHash = "x", TimeZone = "UTC", Culture = "en-US" });
        await context.SaveChangesAsync();
        var id = await AddSnoozableReminder(context, userId);

        var eventLog = new EventLogService(context, NullLogger<EventLogService>.Instance);
        var activities = new ActivityService(context, TestPlatform.Users(context), new ActivityRepository(context), eventLog, new TagDayLockService(context));
        var service = new ReminderService(context, TestPlatform.Users(context), activities, eventLog, NullLogger<ReminderService>.Instance);
        var until = DateTime.UtcNow.AddMinutes(45);

        await service.Snooze(id, until, userId);
        context.ChangeTracker.Clear();
        var listed = (await service.GetAll(userId)).Single().SnoozedUntil;

        Assert.Equal(until, listed);
        Assert.Equal(DateTimeKind.Utc, listed!.Value.Kind);
    }
}
