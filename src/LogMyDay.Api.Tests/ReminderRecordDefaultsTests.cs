using LogMyDay.Api.Application.Services;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Api.Infrastructure.Repositories;
using LogMyDay.Domain.Constants;
using LogMyDay.Domain.Entities;
using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogMyDay.Api.Tests;

/// <summary>A reminder on a record type pre-fills some of the fields in the record form it opens.
/// On a real SQLite database, so the values go with their fields and reminders by cascade.</summary>
public sealed class ReminderRecordDefaultsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LogMyDayDbContext _context;
    private readonly RecordTypeService _types;
    private readonly ReminderService _reminders;
    private readonly Guid _userId = Guid.NewGuid();

    public ReminderRecordDefaultsTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _context = new LogMyDayDbContext(new DbContextOptionsBuilder<LogMyDayDbContext>().UseSqlite(_connection).Options);
        _context.Database.EnsureCreated();
        TestPlatform.For(_context).Users.Add(new User { Id = _userId, Email = "t@t", PasswordHash = "x", TimeZone = "UTC", Culture = "en-US" });
        _context.SaveChanges();

        var engine = new TagRuleEngine(_context);
        var eventLog = new EventLogService(_context, NullLogger<EventLogService>.Instance);
        var activities = new ActivityService(_context, TestPlatform.Users(_context), new ActivityRepository(_context), eventLog, new TagDayLockService(_context), engine);
        _types = new RecordTypeService(_context, eventLog);
        _reminders = new ReminderService(_context, TestPlatform.Users(_context), activities, eventLog, NullLogger<ReminderService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private async Task<TagOptionList> ArmOptions()
    {
        var list = new TagOptionList { Name = "Arm", UserId = _userId };
        _context.TagOptionLists.Add(list);
        await _context.SaveChangesAsync();
        _context.TagOptions.AddRange(
            new TagOption { OptionListId = list.Id, Value = "left", DisplayName = "Left arm" },
            new TagOption { OptionListId = list.Id, Value = "right", DisplayName = "Right arm" });
        await _context.SaveChangesAsync();

        return list;
    }

    private async Task<RecordTypeResponse> BloodPressure()
    {
        var arm = await ArmOptions();

        return await _types.Create(new RecordTypeRequest
        {
            Name = "Blood pressure",
            Fields =
            [
                new() { Name = "Systolic", TypeId = InputTypeIds.Integer, DefaultValue = "120" },
                new() { Name = "Arm", TypeId = InputTypeIds.String, OptionListId = arm.Id },
                new() { Name = "Pulse", TypeId = InputTypeIds.Integer, MaxValue = 200 },
                new() { Name = "Note", TypeId = InputTypeIds.String }
            ]
        }, _userId);
    }

    private static int Field(RecordTypeResponse type, string name) => type.Fields.Single(f => f.Name == name).TagId;

    private static RecordFieldDefault Value(RecordTypeResponse type, string field, string? value) =>
        new() { TagId = Field(type, field), Value = value };

    private async Task<ReminderResponse> Read(int id)
    {
        _context.ChangeTracker.Clear();

        return (await _reminders.GetAll(_userId)).Single(r => r.Id == id);
    }

    private static ReminderRequest Request(int? completionTagId, List<RecordFieldDefault>? defaults) =>
        new() { Title = "Measure blood pressure", CompletionTagId = completionTagId, RecordDefaults = defaults };

    private static string?[] Shown(ReminderResponse reminder) =>
        (reminder.RecordDefaults ?? []).Select(d => $"{d.FieldName}={d.Value}").ToArray<string?>();

    [Fact]
    public async Task AReminderOnARecordType_StoresItsValuesAsValuesOfTheirFields_InFieldOrder()
    {
        var type = await BloodPressure();

        var created = await _reminders.Create(Request(type.Id,
        [
            Value(type, "Pulse", " 70 "),
            Value(type, "Arm", "RIGHT"),
            Value(type, "Note", "  ")
        ]), _userId);

        Assert.Equal(new string?[] { "Arm=right", "Pulse=70" }, Shown(created));
        Assert.Equal(new string?[] { "Arm=right", "Pulse=70" }, Shown(await Read(created.Id)));
        Assert.Equal([Field(type, "Arm"), Field(type, "Pulse")], created.RecordDefaults!.Select(d => d.TagId));
    }

    [Fact]
    public async Task AValueThatDoesNotFit_IsRefused_NamingItsField_AndNothingIsSaved()
    {
        var type = await BloodPressure();
        var other = await _types.Create(new RecordTypeRequest { Name = "Weight", Fields = [new() { Name = "Morning", TypeId = InputTypeIds.Decimal }] }, _userId);
        var plain = new Tag { TagName = "Vitamin D", InputTypeId = InputTypeIds.Boolean, TimeGranularity = TimeGranularity.Daily, UserId = _userId };
        _context.Tags.Add(plain);
        await _context.SaveChangesAsync();

        var aboveMax = await Assert.ThrowsAsync<ArgumentException>(() => _reminders.Create(Request(type.Id, [Value(type, "Pulse", "250")]), _userId));
        Assert.Contains("Pulse must be at most 200", aboveMax.Message);

        var notAnOption = await Assert.ThrowsAsync<ArgumentException>(() => _reminders.Create(Request(type.Id, [Value(type, "Arm", "leg")]), _userId));
        Assert.Contains("Arm", notAnOption.Message);

        var otherTypesField = await Assert.ThrowsAsync<ArgumentException>(() => _reminders.Create(Request(type.Id, [Value(other, "Morning", "72")]), _userId));
        Assert.Contains("is not a field of 'Blood pressure'", otherTypesField.Message);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _reminders.Create(Request(type.Id, [Value(type, "Pulse", "70"), Value(type, "Pulse", "71")]), _userId));
        await Assert.ThrowsAsync<ArgumentException>(() => _reminders.Create(Request(plain.Id, [Value(type, "Pulse", "70")]), _userId));

        Assert.False(await _context.Reminders.AnyAsync());
        Assert.False(await _context.ReminderFieldDefaults.AnyAsync());
    }

    [Fact]
    public async Task UpdatingAReminder_KeepsReplacesClearsAndDropsItsValues()
    {
        var type = await BloodPressure();
        var other = await _types.Create(new RecordTypeRequest { Name = "Weight", Fields = [new() { Name = "Morning", TypeId = InputTypeIds.Decimal }] }, _userId);
        var reminder = await _reminders.Create(Request(type.Id, [Value(type, "Pulse", "70")]), _userId);

        // Null: a client that doesn't know the values keeps them.
        await _reminders.Update(reminder.Id, Request(type.Id, null), _userId);
        Assert.Equal(new string?[] { "Pulse=70" }, Shown(await Read(reminder.Id)));

        await _reminders.Update(reminder.Id, Request(type.Id, [Value(type, "Systolic", "130"), Value(type, "Pulse", "72")]), _userId);
        Assert.Equal(new string?[] { "Systolic=130", "Pulse=72" }, Shown(await Read(reminder.Id)));

        await _reminders.Update(reminder.Id, Request(type.Id, [Value(type, "Systolic", "135")]), _userId);
        Assert.Equal(new string?[] { "Systolic=135" }, Shown(await Read(reminder.Id)));

        await _reminders.Update(reminder.Id, Request(type.Id, []), _userId);
        Assert.Null((await Read(reminder.Id)).RecordDefaults);

        // Another completion target drops them, even when the request leaves them out.
        await _reminders.Update(reminder.Id, Request(type.Id, [Value(type, "Pulse", "70")]), _userId);
        await _reminders.Update(reminder.Id, Request(other.Id, null), _userId);
        Assert.Null((await Read(reminder.Id)).RecordDefaults);
        Assert.False(await _context.ReminderFieldDefaults.AnyAsync());

        var changes = await _context.EventLogs.Where(e => e.UserId == _userId).Select(e => e.Message).ToListAsync();
        Assert.Contains(changes, m => m.Contains("pre-filled Blood pressure: Pulse=70→none", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangingTheRecordType_DropsValuesThatNoLongerFit_AndRemovedFieldsTakeTheirsAlong()
    {
        var type = await BloodPressure();
        var reminder = await _reminders.Create(Request(type.Id,
        [
            Value(type, "Systolic", "130"),
            Value(type, "Pulse", "70"),
            Value(type, "Note", "after coffee")
        ]), _userId);
        _context.ChangeTracker.Clear();

        // Systolic becomes a decimal, Pulse gets a lower maximum, Note goes.
        await _types.Update(type.Id, new RecordTypeRequest
        {
            Name = "Blood pressure",
            Fields =
            [
                new() { TagId = Field(type, "Systolic"), Name = "Systolic", TypeId = InputTypeIds.Decimal },
                new() { TagId = Field(type, "Arm"), Name = "Arm", TypeId = InputTypeIds.String, OptionListId = type.Fields.Single(f => f.Name == "Arm").OptionListId },
                new() { TagId = Field(type, "Pulse"), Name = "Pulse", TypeId = InputTypeIds.Integer, MaxValue = 60 }
            ]
        }, _userId);

        Assert.Equal(new string?[] { "Systolic=130.00" }, Shown(await Read(reminder.Id)));
        var log = await _context.EventLogs.Where(e => e.UserId == _userId).Select(e => e.Message).ToListAsync();
        Assert.Contains(log, m => m.Contains("dropped pre-filled values of reminders that no longer fit: 'Measure blood pressure': Pulse must be at most 60", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeletingTheReminder_DeletesItsValues()
    {
        var type = await BloodPressure();
        var reminder = await _reminders.Create(Request(type.Id, [Value(type, "Pulse", "70")]), _userId);
        _context.ChangeTracker.Clear();

        await _reminders.Delete(reminder.Id, _userId);

        Assert.False(await _context.ReminderFieldDefaults.AnyAsync());
    }

    [Fact]
    public async Task ABackupKeepsAReminderValues_ByFieldName()
    {
        var type = await BloodPressure();
        await _reminders.Create(Request(type.Id, [Value(type, "Pulse", "70"), Value(type, "Arm", "left")]), _userId);
        _context.ChangeTracker.Clear();
        var backups = new BackupService(_context, NullLogger<BackupService>.Instance, new TagRuleEngine(_context));

        var export = await backups.ExportDataAsync(_userId);
        var exported = Assert.Single(export.Reminders);
        Assert.Equal(["Arm=left", "Pulse=70"], exported.RecordDefaults.Select(d => $"{d.Field}={d.Value}"));

        // A field the record type no longer has is left out, with a warning.
        exported.RecordDefaults.Add(new ReminderRecordDefaultBackup { Field = "Weight", Value = "80" });

        // Clearing keeps reminders, so the old one goes by hand before the restore.
        await backups.ClearDataAsync(_userId);
        _context.Reminders.RemoveRange(_context.Reminders);
        await _context.SaveChangesAsync();
        var imported = await backups.ImportDataAsync(export, clearExistingData: false, _userId);
        Assert.True(imported.Success, string.Join("; ", imported.Errors));
        Assert.Contains(imported.Warnings, w => w.Contains("'Weight'", StringComparison.Ordinal));

        _context.ChangeTracker.Clear();
        var restored = Assert.Single(await _reminders.GetAll(_userId));
        var restoredType = Assert.Single(await _types.GetAll(_userId));
        Assert.Equal(restoredType.Id, restored.CompletionTagId);
        Assert.Equal(new string?[] { "Arm=left", "Pulse=70" }, Shown(restored));
        Assert.Equal([Field(restoredType, "Arm"), Field(restoredType, "Pulse")], restored.RecordDefaults!.Select(d => d.TagId));
    }
}
