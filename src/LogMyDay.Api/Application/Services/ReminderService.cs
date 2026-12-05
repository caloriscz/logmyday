using System.Globalization;
using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Domain.Constants;
using LogMyDay.Domain.Entities;
using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LogMyDay.Api.Application.Services;

public class ReminderService : IReminderService
{
    private readonly LogMyDayDbContext _context;
    private readonly IUserDirectory _users;
    private readonly IActivityService _activityService;
    private readonly IEventLogService _eventLogService;
    private readonly ILogger<ReminderService> _logger;

    public ReminderService(LogMyDayDbContext context, IUserDirectory users, IActivityService activityService, IEventLogService eventLogService, ILogger<ReminderService> logger)
    {
        _context = context;
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _activityService = activityService;
        _eventLogService = eventLogService;
        _logger = logger;
    }

    public async Task<IList<ReminderResponse>> GetAll(Guid userId, DateOnly? date = null)
    {
        var user = await _users.Find(userId);

        var reminders = await _context.Reminders
            .AsNoTracking()
            .Include(i => i.CompletionTag)
            .Include(i => i.FieldDefaults).ThenInclude(d => d.FieldTag)
            .Include(i => i.Trigger)
            .Where(i => i.UserId == userId)
            .ToListAsync();

        var lockedTagIds = await GetLockedTagIds(userId, date, user);

        var refDate = ReferenceLocalDate(date, user);
        var weekStart = GetWeekStart(refDate, ResolveFirstDayOfWeek(user));
        var reminderIds = reminders.Select(r => r.Id).ToList();

        var dayRows = await _context.ReminderDays
            .AsNoTracking()
            .Where(d => reminderIds.Contains(d.ReminderId) && (d.Date == refDate || d.Date == weekStart))
            .ToListAsync();

        var dayLookup = dayRows.ToDictionary(d => (d.ReminderId, d.Date));

        return reminders
            .OrderBy(i => i.NotifyAt ?? TimeOnly.MaxValue)
            .ThenBy(i => i.DisplayOrder)
            .ThenBy(i => i.DateCreated)
            .Select(i =>
            {
                dayLookup.TryGetValue((i.Id, PeriodDate(i, refDate, user)), out var day);
                return MapItemToResponse(i, day, lockedTagIds);
            })
            .ToList();
    }

    public async Task<ReminderResponse> Create(ReminderRequest request, Guid userId)
    {
        Domain.Entities.Tag? completionTag = null;
        if (request.CompletionTagId.HasValue)
        {
            completionTag = await _context.Tags.AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.CompletionTagId.Value && t.UserId == userId)
                ?? throw new KeyNotFoundException("Tag not found");
            EnsureLoggable(completionTag);
        }

        var defaults = request.RecordDefaults == null ? [] : await ResolveRecordDefaults(completionTag, request.RecordDefaults);

        var item = new Domain.Entities.Reminder
        {
            UserId = userId,
            Title = request.Title,
            Notes = request.Notes,
            NotifyAt = request.NotifyAt,
            DisplayOrder = request.DisplayOrder,
            RecurrenceType = NormalizeRecurrence(request.RecurrenceType),
            AutoLogMode = request.AutoLogMode,
            MonitorFromDate = request.MonitorFromDate,
            MonitorToDate = request.MonitorToDate,
            CompletionTagId = request.CompletionTagId,
            AllowUnfilled = request.AllowUnfilled,
            DateCreated = DateTime.UtcNow,
            FieldDefaults = defaults.Select(d => new ReminderFieldDefault { UserId = userId, FieldTagId = d.Field.Id, Value = d.Value }).ToList()
        };

        _context.Reminders.Add(item);
        await _context.SaveChangesAsync();

        item.CompletionTag = completionTag;

        await _eventLogService.Log(userId, EventLogLevel.Info,
            $"Reminder '{item.Title}' created (auto-log {item.AutoLogMode}, recurrence {item.RecurrenceType}, completionTag {completionTag?.TagName ?? Describe(item.CompletionTagId)}, monitorRange {Describe(item.MonitorFromDate)}..{Describe(item.MonitorToDate)}{(defaults.Count > 0 ? $", pre-filled {DescribeDefaults(defaults)}" : string.Empty)})");

        var response = MapItemToResponse(item);
        response.RecordDefaults = completionTag is { IsRecordType: true } && defaults.Count > 0
            ? defaults.Select(d => ToDefault(completionTag, d.Field, d.Value)).ToList()
            : null;

        return response;
    }

    // A reminder on a record type may pre-fill some of its fields. Each value is checked as a value
    // of its field and stored as one; empty values are left out.
    private async Task<List<(Domain.Entities.Tag Field, string Value)>> ResolveRecordDefaults(Domain.Entities.Tag? completionTag, List<RecordFieldDefault> requested)
    {
        var given = requested.Where(d => !string.IsNullOrWhiteSpace(d.Value)).ToList();
        if (given.Count == 0)
        {
            return [];
        }

        if (completionTag is not { IsRecordType: true })
        {
            throw new ArgumentException("Pre-filled values need a record type as the completion target.");
        }

        if (given.GroupBy(d => d.TagId).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("A field is pre-filled twice.");
        }

        var fields = await _context.Tags.AsNoTracking().Where(t => t.RecordTypeId == completionTag.Id).ToDictionaryAsync(t => t.Id);
        var listIds = fields.Values.Where(f => f.OptionListId != null).Select(f => f.OptionListId!.Value).Distinct().ToList();
        var options = (await _context.TagOptions.AsNoTracking().Where(o => listIds.Contains(o.OptionListId)).ToListAsync())
            .ToLookup(o => o.OptionListId);

        var result = new List<(Domain.Entities.Tag Field, string Value)>();
        foreach (var value in given)
        {
            if (!fields.TryGetValue(value.TagId, out var field))
            {
                throw new ArgumentException($"Tag {value.TagId} is not a field of '{completionTag.TagName}'.");
            }

            var fieldName = RecordFieldValues.FieldName(completionTag.TagName, field.TagName);
            var fieldOptions = field.OptionListId is int listId ? options[listId].ToList() : null;
            result.Add((field, RecordFieldValues.Normalize(field, fieldName, value.Value, fieldOptions)!));
        }

        return result.OrderBy(d => d.Field.RecordFieldOrder).ThenBy(d => d.Field.Id).ToList();
    }

    // Pre-filled values belong to the reminder's record type: null keeps them while it stays the
    // completion target, and another target drops them. Says what changed, for the event log.
    private async Task<string?> ApplyRecordDefaults(Domain.Entities.Reminder item, Domain.Entities.Tag? completionTag, List<RecordFieldDefault>? requested, Guid userId)
    {
        var stillFits = completionTag is { IsRecordType: true }
            && item.FieldDefaults.All(d => d.FieldTag?.RecordTypeId == completionTag.Id);
        if (requested == null && stillFits)
        {
            return null;
        }

        var wanted = requested == null ? [] : await ResolveRecordDefaults(completionTag, requested);
        var before = DescribeDefaults(item.FieldDefaults
            .Where(d => d.FieldTag != null)
            .Select(d => (d.FieldTag!, d.Value))
            .OrderBy(d => d.Item1.RecordFieldOrder)
            .ToList());

        foreach (var gone in item.FieldDefaults.Where(d => wanted.All(w => w.Field.Id != d.FieldTagId)).ToList())
        {
            item.FieldDefaults.Remove(gone);
            _context.ReminderFieldDefaults.Remove(gone);
        }

        foreach (var (field, value) in wanted)
        {
            var existing = item.FieldDefaults.FirstOrDefault(d => d.FieldTagId == field.Id);
            if (existing != null)
            {
                existing.Value = value;
            }
            else
            {
                item.FieldDefaults.Add(new ReminderFieldDefault { UserId = userId, FieldTagId = field.Id, Value = value });
            }
        }

        var after = DescribeDefaults(wanted);

        return before == after ? null : $"pre-filled {before}→{after}";
    }

    private static string DescribeDefaults(IReadOnlyCollection<(Domain.Entities.Tag Field, string Value)> defaults)
        => defaults.Count == 0 ? "none" : string.Join(", ", defaults.Select(d => $"{d.Field.TagName}={d.Value}"));

    private static RecordFieldDefault ToDefault(Domain.Entities.Tag recordType, Domain.Entities.Tag field, string value) => new()
    {
        TagId = field.Id,
        FieldName = RecordFieldValues.FieldName(recordType.TagName, field.TagName),
        Value = value
    };

    // A reminder logs to a tag that takes values on their own, or to a record type, which
    // completes through its record form. Not to a computed tag (its values come from its rule)
    // and not to a record field.
    private static void EnsureLoggable(Domain.Entities.Tag tag)
    {
        if (tag.IsComputed)
        {
            throw new InvalidOperationException($"'{tag.TagName}' is computed by a rule and cannot be a reminder's completion tag.");
        }

        // A field is logged together with its record type's other fields, never on its own.
        if (tag.RecordTypeId != null)
        {
            throw new InvalidOperationException($"'{tag.TagName}' is a field of a record type and cannot be a reminder's completion tag.");
        }
    }

    public async Task Update(int id, ReminderRequest request, Guid userId)
    {
        var item = await _context.Reminders
            .Include(i => i.CompletionTag)
            .Include(i => i.FieldDefaults).ThenInclude(d => d.FieldTag)
            .FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId);

        if (item == null)
        {
            throw new KeyNotFoundException("Reminder not found");
        }

        Domain.Entities.Tag? completionTag = null;
        if (request.CompletionTagId.HasValue)
        {
            completionTag = await _context.Tags.AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.CompletionTagId.Value && t.UserId == userId)
                ?? throw new KeyNotFoundException("Tag not found");
            EnsureLoggable(completionTag);
        }

        var oldNotifyAt = item.NotifyAt;
        var oldRecurrence = item.RecurrenceType;
        var oldIsDone = item.IsDone;
        var oldAutoLogMode = item.AutoLogMode;
        var oldMonitorFromDate = item.MonitorFromDate;
        var oldMonitorToDate = item.MonitorToDate;
        var oldCompletionTagId = item.CompletionTagId;
        var oldCompletionTagName = item.CompletionTag?.TagName;

        item.Title = request.Title;
        item.Notes = request.Notes;
        item.NotifyAt = request.NotifyAt;
        item.DisplayOrder = request.DisplayOrder;
        item.RecurrenceType = NormalizeRecurrence(request.RecurrenceType);
        item.AutoLogMode = request.AutoLogMode;
        item.MonitorFromDate = request.MonitorFromDate;
        item.MonitorToDate = request.MonitorToDate;
        item.CompletionTagId = request.CompletionTagId;
        item.AllowUnfilled = request.AllowUnfilled;
        var defaultsChange = await ApplyRecordDefaults(item, completionTag, request.RecordDefaults, userId);

        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "[reminder-diag] event=update reminderId={ItemId} userId={UserId} oldNotifyAt={OldNotifyAt} newNotifyAt={NewNotifyAt} oldRecurrence={OldRecurrence} newRecurrence={NewRecurrence} oldIsDone={OldIsDone}",
            item.Id, userId,
            oldNotifyAt?.ToString("HH:mm") ?? "null", item.NotifyAt?.ToString("HH:mm") ?? "null",
            oldRecurrence, item.RecurrenceType, oldIsDone);

        // Audit config changes to the (synced) event log so behaviour-affecting settings —
        // especially auto-log mode and the monitoring window — are visible after the fact.
        var changes = new List<string>();
        if (oldAutoLogMode != item.AutoLogMode)
        {
            changes.Add($"auto-log {oldAutoLogMode}→{item.AutoLogMode}");
        }
        if (oldRecurrence != item.RecurrenceType)
        {
            changes.Add($"recurrence {oldRecurrence}→{item.RecurrenceType}");
        }
        if (oldMonitorFromDate != item.MonitorFromDate || oldMonitorToDate != item.MonitorToDate)
        {
            changes.Add($"monitorRange {Describe(oldMonitorFromDate)}..{Describe(oldMonitorToDate)}→{Describe(item.MonitorFromDate)}..{Describe(item.MonitorToDate)}");
        }
        if (oldNotifyAt != item.NotifyAt)
        {
            changes.Add($"notifyAt {oldNotifyAt?.ToString("HH:mm") ?? "none"}→{item.NotifyAt?.ToString("HH:mm") ?? "none"}");
        }
        if (oldCompletionTagId != item.CompletionTagId)
        {
            var newTagName = await ResolveTagName(item.CompletionTagId);
            changes.Add($"completionTag {oldCompletionTagName ?? Describe(oldCompletionTagId)}→{newTagName ?? Describe(item.CompletionTagId)}");
        }
        if (defaultsChange != null)
        {
            changes.Add(defaultsChange);
        }

        if (changes.Count > 0)
        {
            await _eventLogService.Log(userId, EventLogLevel.Info,
                $"Reminder '{item.Title}' settings changed: {string.Join("; ", changes)}");
        }
    }

    private async Task<string?> ResolveTagName(int? tagId)
        => tagId.HasValue
            ? await _context.Tags.AsNoTracking().Where(t => t.Id == tagId.Value).Select(t => t.TagName).FirstOrDefaultAsync()
            : null;

    private static string Describe(int? value) => value?.ToString() ?? "none";

    private static string Describe(DateOnly? value) => value?.ToString("yyyy-MM-dd") ?? "none";

    public async Task Delete(int id, Guid userId)
    {
        var item = await LoadItemForUser(id, userId);
        _context.Reminders.Remove(item);
        await _context.SaveChangesAsync();
    }

    public async Task<ReminderResponse> Complete(int id, ReminderCompleteRequest request, Guid userId)
    {
        var item = await _context.Reminders
            .Include(i => i.CompletionTag)
            .Include(i => i.FieldDefaults).ThenInclude(d => d.FieldTag)
            .FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId);

        if (item == null)
        {
            throw new KeyNotFoundException("Reminder not found");
        }

        var user = await _users.Find(userId);

        // DoneAt is UTC; the auto-logged activity is stored in naive local time like every other activity.
        var doneLocal = ToUserLocalTime(request.DoneAt, user);

        // A record type completes with the record its form saved that day; completing logs nothing more.
        var completesWithRecord = item.CompletionTag?.IsRecordType == true;
        if (completesWithRecord)
        {
            await RecordCompletion.EnsureLogged(_context, request.RecordId, item.CompletionTag!.Id, item.CompletionTag.TagName, DateOnly.FromDateTime(doneLocal), userId);
        }

        // Legacy scalars kept in sync for rollback safety; the read path uses the day row.
        item.IsDone = true;
        item.DoneAt = request.DoneAt;

        var doneLocalDate = DateOnly.FromDateTime(doneLocal);
        var day = await GetOrCreateDay(item.Id, userId, PeriodDate(item, doneLocalDate, user));
        day.IsDone = true;
        day.DoneAt = request.DoneAt;
        day.IsSkipped = false;
        day.SkippedAt = null;
        day.CompletionValue = request.CompletionValue;
        day.SnoozedUntil = null;

        _logger.LogInformation(
            "[reminder-diag] event=complete reminderId={ItemId} userId={UserId} doneAt={DoneAt:o} notifyAt={NotifyAt} recurrence={Recurrence}",
            item.Id, userId, request.DoneAt, item.NotifyAt?.ToString("HH:mm") ?? "null", item.RecurrenceType);

        if (item.CompletionTagId.HasValue && !completesWithRecord)
        {
            await LogActivityAsync(item, request.CompletionValue, doneLocal, userId);
        }

        await PruneOldDays(item, user);
        await _context.SaveChangesAsync();

        if (completesWithRecord)
        {
            await _eventLogService.Log(userId, EventLogLevel.Info,
                $"Reminder '{item.Title}' completed with record {request.RecordId} of '{item.CompletionTag!.TagName}'");
        }

        return MapItemToResponse(item, day);
    }

    private async Task LogActivityAsync(Domain.Entities.Reminder item, string? completionValue, DateTime doneAt, Guid userId)
    {
        var activityRequest = new ActivityRequest
        {
            PrimaryTagId = item.CompletionTagId!.Value,
            Description = completionValue ?? item.Notes,
            DateStarted = doneAt
        };

        // ResetIfExists replaces the entry of the completion's own local day only, not the
        // reminder's monitoring window, so each day keeps its own activity. It goes through
        // ActivityService so it gets the same validation and event log as any other write.
        if (item.AutoLogMode == AutoLogMode.ResetIfExists)
        {
            await _activityService.ReplaceForDay(activityRequest, userId);
        }
        else
        {
            await _activityService.Create(activityRequest, userId);
        }

        _logger.LogInformation("Auto-logged activity for tag {TagId} on reminder {ItemId} completion ({Mode})", item.CompletionTagId.Value, item.Id, item.AutoLogMode);
    }

    // The value a skip records, by the completion tag's input type: an explicit zero for types that
    // cannot be meaningfully empty, otherwise null (string/date/time/untyped — stored as empty).
    private static string? ZeroValueForInputType(int? inputTypeId) => inputTypeId switch
    {
        InputTypeIds.Boolean => "false",
        InputTypeIds.Integer or InputTypeIds.Decimal or InputTypeIds.Percentage
            or InputTypeIds.StarRating or InputTypeIds.StarRating10
            or InputTypeIds.Score or InputTypeIds.Score10 => "0",
        _ => null
    };

    // A completion's DoneAt is UTC (an unspecified kind is read as UTC). Activities are stored in
    // naive local time in the user's time zone, so the auto-logged row and the ResetIfExists
    // same-day window use this local value.
    private static DateTime ToUserLocalTime(DateTime doneAt, User? user)
    {
        var utc = doneAt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(doneAt, DateTimeKind.Utc)
            : doneAt.ToUniversalTime();

        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, ResolveTimeZone(user)), DateTimeKind.Unspecified);
    }

    public async Task<ReminderResponse> Reopen(int id, Guid userId)
    {
        var item = await LoadItemForUser(id, userId);
        var user = await _users.Find(userId);

        item.IsDone = false;
        item.DoneAt = null;

        var periodDate = PeriodDate(item, ReferenceLocalDate(null, user), user);
        var day = await _context.ReminderDays
            .FirstOrDefaultAsync(d => d.ReminderId == id && d.Date == periodDate);
        if (day != null)
        {
            day.IsDone = false;
            day.DoneAt = null;
            day.CompletionValue = null;
        }

        await _context.SaveChangesAsync();

        return MapItemToResponse(item, day);
    }

    public async Task<ReminderResponse> Skip(int id, Guid userId, DateOnly? date = null)
    {
        var item = await _context.Reminders
            .Include(i => i.CompletionTag)
            .Include(i => i.FieldDefaults).ThenInclude(d => d.FieldTag)
            .FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId);

        if (item == null)
        {
            throw new KeyNotFoundException("Reminder not found");
        }

        var user = await _users.Find(userId);
        var tz = ResolveTimeZone(user);
        var localDate = ReferenceLocalDate(date, user);

        var skippedAt = DateTime.UtcNow;
        if (date.HasValue)
        {
            var localMidnight = date.Value.ToDateTime(TimeOnly.MinValue);
            item.SkippedAt = TimeZoneInfo.ConvertTimeToUtc(localMidnight, tz);
        }
        else
        {
            item.SkippedAt = skippedAt;
        }

        var day = await GetOrCreateDay(item.Id, userId, PeriodDate(item, localDate, user));
        day.IsSkipped = true;
        day.SkippedAt = skippedAt;
        day.SnoozedUntil = null;

        // A skip records a value so an otherwise empty day has an explicit data point instead of a
        // gap: 0 for numeric/rating types, false for Boolean, empty for string. It is written only
        // when the tag has nothing on that local day and the day is not locked, so re-skipping the
        // same day is idempotent and a skip never contradicts a value that is already logged. A
        // record type has no placeholder value, so a skip logs nothing for it.
        if (item.CompletionTag?.IsRecordType == true)
        {
            await _eventLogService.Log(userId, EventLogLevel.Info,
                $"Reminder '{item.Title}' skipped — nothing logged, '{item.CompletionTag.TagName}' is a record type");
        }
        else if (item.CompletionTagId.HasValue)
        {
            var tagId = item.CompletionTagId.Value;
            var zeroValue = ZeroValueForInputType(item.CompletionTag?.InputTypeId);
            day.CompletionValue = zeroValue;

            var dayHasData = await _activityService.HasActivityForTagOnDate(tagId, localDate, userId);
            var dayLocked = await _context.TagDayLocks
                .AnyAsync(l => l.UserId == userId && l.TagId == tagId && l.Date == localDate && l.IsLocked);

            if (!dayHasData && !dayLocked)
            {
                await _activityService.Create(new ActivityRequest
                {
                    PrimaryTagId = tagId,
                    Description = zeroValue,
                    DateStarted = localDate.ToDateTime(new TimeOnly(12, 0))
                }, userId, isSkipMarker: true);

                await _eventLogService.Log(userId, EventLogLevel.Info,
                    $"Reminder '{item.Title}' skipped — logged '{zeroValue ?? "(empty)"}' to '{item.CompletionTag?.TagName ?? "?"}'");
            }
            else
            {
                await _eventLogService.Log(userId, EventLogLevel.Info,
                    $"Reminder '{item.Title}' skipped — nothing logged, '{item.CompletionTag?.TagName ?? "?"}' is {(dayLocked ? "locked" : "already filled")} for {localDate:yyyy-MM-dd}");
            }
        }

        await PruneOldDays(item, user);
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "[reminder-diag] event=skip reminderId={ItemId} userId={UserId} skippedAt={SkippedAt:o} recurrence={Recurrence}",
            item.Id, userId, item.SkippedAt, item.RecurrenceType);

        return MapItemToResponse(item, day);
    }

    public async Task<ReminderResponse> Unskip(int id, Guid userId, DateOnly? date = null)
    {
        var item = await LoadItemForUser(id, userId);
        var user = await _users.Find(userId);

        item.SkippedAt = null;

        var periodDate = PeriodDate(item, ReferenceLocalDate(date, user), user);
        var day = await _context.ReminderDays
            .FirstOrDefaultAsync(d => d.ReminderId == id && d.Date == periodDate);
        if (day != null)
        {
            day.IsSkipped = false;
            day.SkippedAt = null;
        }

        await _context.SaveChangesAsync();

        return MapItemToResponse(item, day);
    }

    public async Task<ReminderResponse> Snooze(int id, DateTime until, Guid userId)
    {
        var item = await LoadItemForUser(id, userId);

        if (item.NotifyAt is not { } notifyAt)
        {
            throw new ArgumentException($"Reminder '{item.Title}' has no notification time, so there is nothing to move.");
        }

        var untilUtc = AsUtc(until);
        if (untilUtc <= DateTime.UtcNow)
        {
            throw new ArgumentException("The new time must be later than now.");
        }

        var user = await _users.Find(userId);
        var today = ReferenceLocalDate(null, user);
        var untilLocal = TimeZoneInfo.ConvertTimeFromUtc(untilUtc, ResolveTimeZone(user));

        // Today only: tomorrow the reminder rings at its regular time again.
        if (DateOnly.FromDateTime(untilLocal) != today)
        {
            throw new ArgumentException("A reminder can be moved to later today only; tomorrow it rings at its regular time.");
        }

        var lockedTagIds = await GetLockedTagIds(userId, today, user);
        var day = await GetOrCreateDay(item.Id, userId, PeriodDate(item, today, user));
        var current = MapItemToResponse(item, day, lockedTagIds);

        if (current.IsDone || current.IsSkipped)
        {
            throw new InvalidOperationException($"Reminder '{item.Title}' is already {(current.IsDone ? "done" : "skipped")} today.");
        }

        day.SnoozedUntil = untilUtc;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "[reminder-diag] event=snooze reminderId={ItemId} userId={UserId} until={Until:o} notifyAt={NotifyAt}",
            item.Id, userId, untilUtc, notifyAt.ToString("HH:mm"));

        await _eventLogService.Log(userId, EventLogLevel.Info,
            $"Reminder '{item.Title}' moved to {untilLocal:HH:mm} today (regular time {notifyAt:HH:mm})");

        return MapItemToResponse(item, day, lockedTagIds);
    }

    // A DateTime from a request or from SQLite, read as UTC when its kind is unspecified.
    private static DateTime AsUtc(DateTime value)
        => value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

    public async Task Reorder(IList<ReminderReorderRequest> items, Guid userId)
    {
        var itemIds = items.Select(i => i.Id).ToList();
        var dbItems = await _context.Reminders
            .Where(i => i.UserId == userId && itemIds.Contains(i.Id))
            .ToListAsync();

        foreach (var dbItem in dbItems)
        {
            var req = items.FirstOrDefault(r => r.Id == dbItem.Id);
            if (req != null)
            {
                dbItem.DisplayOrder = req.DisplayOrder;
            }
        }

        await _context.SaveChangesAsync();
    }

    private async Task<Domain.Entities.Reminder> LoadItemForUser(int id, Guid userId)
    {
        var item = await _context.Reminders
            .Include(i => i.CompletionTag)
            .Include(i => i.FieldDefaults).ThenInclude(d => d.FieldTag)
            .FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId);

        if (item == null)
        {
            throw new KeyNotFoundException("Reminder not found");
        }

        return item;
    }

    private async Task<ReminderDay> GetOrCreateDay(int reminderId, Guid userId, DateOnly date)
    {
        var day = await _context.ReminderDays
            .FirstOrDefaultAsync(d => d.ReminderId == reminderId && d.Date == date);

        if (day == null)
        {
            day = new ReminderDay { ReminderId = reminderId, UserId = userId, Date = date };
            _context.ReminderDays.Add(day);
        }

        return day;
    }

    // Drop ReminderDay rows that have aged out of the reminder's window: its monitoring window when
    // set, otherwise 365 days. Never touches the current period's row.
    private async Task PruneOldDays(Domain.Entities.Reminder item, User? user)
    {
        var today = ReferenceLocalDate(null, user);
        var currentPeriod = PeriodDate(item, today, user);

        var cutoff = item.MonitorFromDate ?? today.AddDays(-365);

        if (cutoff > currentPeriod)
        {
            cutoff = currentPeriod;
        }

        var stale = await _context.ReminderDays
            .Where(d => d.ReminderId == item.Id && d.Date < cutoff)
            .ToListAsync();

        if (stale.Count > 0)
        {
            _context.ReminderDays.RemoveRange(stale);
        }
    }

    private async Task<HashSet<int>> GetLockedTagIds(Guid userId, DateOnly? date, User? user)
    {
        var referenceDate = date ?? DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ResolveTimeZone(user)));

        return await _context.TagDayLocks
            .AsNoTracking()
            .Where(l => l.UserId == userId && l.Date == referenceDate && l.IsLocked)
            .Select(l => l.TagId)
            .ToHashSetAsync();
    }

    internal static ReminderResponse MapItemToResponse(Domain.Entities.Reminder item, ReminderDay? day = null, HashSet<int>? lockedTagIds = null)
    {
        var isTagLocked = item.CompletionTagId.HasValue
            && lockedTagIds != null
            && lockedTagIds.Contains(item.CompletionTagId.Value);

        // Non-recurring reminders are one-shot: their done state lives on the reminder itself.
        // Recurring reminders read this period's state from its ReminderDay row.
        var isNone = item.RecurrenceType == RecurrenceType.None;
        var isDone = isNone ? item.IsDone : (day?.IsDone ?? false);
        var doneAt = isNone ? item.DoneAt : day?.DoneAt;
        var isSkipped = !isNone && (day?.IsSkipped ?? false);

        // A moved notification is reported only while it is still ahead and the period is open.
        DateTime? snoozedUntil = day?.SnoozedUntil is { } until && AsUtc(until) > DateTime.UtcNow
            && !isDone && !isSkipped && !isTagLocked
                ? AsUtc(until)
                : null;

        return new ReminderResponse
        {
            Id = item.Id,
            Title = item.Title,
            Notes = item.Notes,
            NotifyAt = item.NotifyAt,
            IsDone = isDone,
            DoneAt = doneAt,
            IsSkipped = isTagLocked || isSkipped,
            IsTagDayLocked = isTagLocked,
            SnoozedUntil = snoozedUntil,
            DisplayOrder = item.DisplayOrder,
            DateCreated = item.DateCreated,
            RecurrenceType = item.RecurrenceType,
            AutoLogMode = item.AutoLogMode,
            MonitorFromDate = item.MonitorFromDate,
            MonitorToDate = item.MonitorToDate,
            CompletionTagId = item.CompletionTagId,
            CompletionTagName = item.CompletionTag?.TagName,
            CompletionTagInputTypeId = item.CompletionTag?.InputTypeId,
            CompletionIsRecordType = item.CompletionTag?.IsRecordType == true,
            RecordDefaults = RecordDefaultsOf(item),
            TriggerId = item.TriggerId,
            TriggerName = item.Trigger?.Name,
            AllowUnfilled = item.AllowUnfilled
        };
    }

    // The pre-filled values as loaded with the reminder (Include FieldDefaults and their FieldTag).
    private static List<RecordFieldDefault>? RecordDefaultsOf(Domain.Entities.Reminder item)
    {
        if (item.CompletionTag is not { IsRecordType: true } type || item.FieldDefaults.Count == 0)
        {
            return null;
        }

        return item.FieldDefaults
            .Where(d => d.FieldTag != null)
            .OrderBy(d => d.FieldTag!.RecordFieldOrder)
            .ThenBy(d => d.FieldTagId)
            .Select(d => ToDefault(type, d.FieldTag!, d.Value))
            .ToList();
    }

    private static DateOnly ReferenceLocalDate(DateOnly? date, User? user)
        => date ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ResolveTimeZone(user)));

    // Reminders are recurring only (Daily or Weekly). None is a leftover from the shared
    // Basic/Reminder todo table; coerce it to Daily so no None reminder can be stored.
    private static RecurrenceType NormalizeRecurrence(RecurrenceType recurrence)
        => recurrence == RecurrenceType.None ? RecurrenceType.Daily : recurrence;

    // The period day a ReminderDay row is keyed by: the calendar day for Daily/None,
    // the week-start date for Weekly.
    private static DateOnly PeriodDate(Domain.Entities.Reminder item, DateOnly localDate, User? user)
        => item.RecurrenceType == RecurrenceType.Weekly
            ? GetWeekStart(localDate, ResolveFirstDayOfWeek(user))
            : localDate;

    private static TimeZoneInfo ResolveTimeZone(User? user)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(user?.TimeZone ?? "UTC");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private static DayOfWeek ResolveFirstDayOfWeek(User? user)
    {
        try
        {
            return new CultureInfo(user?.Culture ?? "en-US").DateTimeFormat.FirstDayOfWeek;
        }
        catch (CultureNotFoundException)
        {
            return DayOfWeek.Monday;
        }
    }

    private static DateOnly GetWeekStart(DateOnly date, DayOfWeek firstDay)
    {
        var diff = ((int)date.DayOfWeek - (int)firstDay + 7) % 7;
        return date.AddDays(-diff);
    }
}
