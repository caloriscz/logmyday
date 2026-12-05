using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Domain.Entities;
using LogMyDay.Domain.Enums;
using LogMyDay.Domain.Helpers;
using LogMyDay.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogMyDay.Api.Application.Services;

/// <summary>Record types: a record type is a tag (<see cref="Tag.IsRecordType"/>) that holds no
/// values, and its fields are tags that point to it. "Once per day" is the type tag's
/// <see cref="Tag.IsRepeatable"/> switched off.</summary>
public class RecordTypeService : IRecordTypeService
{
    private const int MaxFields = 20;
    private const int MaxNameLength = 100;

    private readonly LogMyDayDbContext _context;
    private readonly IEventLogService _eventLogService;

    public RecordTypeService(LogMyDayDbContext context, IEventLogService eventLogService)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _eventLogService = eventLogService ?? throw new ArgumentNullException(nameof(eventLogService));
    }

    public async Task<IList<RecordTypeResponse>> GetAll(Guid userId)
    {
        var types = await TypesWithFields()
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.TagName)
            .ToListAsync();

        var recordCounts = await _context.Records
            .Where(r => r.UserId == userId)
            .GroupBy(r => r.RecordTypeId)
            .Select(g => new { TypeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(c => c.TypeId, c => c.Count);
        var valueCounts = await ValueCounts(userId);

        return types.Select(t => MapToResponse(t, recordCounts.GetValueOrDefault(t.Id), valueCounts)).ToList();
    }

    public async Task<RecordTypeResponse> GetById(int id, Guid userId)
    {
        var type = await LoadType(id, userId);
        var recordCount = await _context.Records.CountAsync(r => r.RecordTypeId == id);

        return MapToResponse(type, recordCount, await ValueCounts(userId));
    }

    public async Task<RecordTypeResponse> Create(RecordTypeRequest request, Guid userId)
    {
        var name = await ValidateType(request, userId, typeId: null);
        var (fields, inputTypes) = await ValidateFields(request, name, userId, existing: null);

        await using var transaction = await BeginWriteTransaction();

        var type = new Tag
        {
            TagName = name,
            UserId = userId,
            IsRecordType = true,
            GroupId = request.GroupId,
            IsRepeatable = !request.OncePerDay
        };
        _context.Tags.Add(type);
        await _context.SaveChangesAsync();

        for (var i = 0; i < fields.Count; i++)
        {
            var tag = new Tag { TagName = string.Empty, UserId = userId };
            ApplyField(tag, type, fields[i], i, inputTypes[fields[i].TypeId]);
            _context.Tags.Add(tag);
        }

        await _context.SaveChangesAsync();
        await CommitIfOwned(transaction);

        await _eventLogService.Log(userId, EventLogLevel.Info,
            $"Record type '{type.TagName}' created with fields {string.Join(", ", fields.Select(f => $"'{f.Name}'"))}{(type.IsRepeatable ? string.Empty : " (once per day)")}");

        return await GetById(type.Id, userId);
    }

    public async Task<RecordTypeResponse> Update(int id, RecordTypeRequest request, Guid userId)
    {
        var type = await LoadType(id, userId);
        var name = await ValidateType(request, userId, typeId: id);
        var (fields, inputTypes) = await ValidateFields(request, name, userId, existing: type);

        var keptIds = fields.Where(f => f.TagId != null).Select(f => f.TagId!.Value).ToHashSet();
        var removed = type.RecordFields.Where(f => !keptIds.Contains(f.Id)).ToList();
        var removedIds = removed.Select(f => f.Id).ToList();
        if (removedIds.Count > 0)
        {
            await EnsureNotReadByRelations(removedIds);
        }

        // A kept field a rule, check or trigger reads keeps its type and option list, as any tag does.
        var retypedIds = fields
            .Where(f => f.TagId != null)
            .Select(f => (Request: f, Field: type.RecordFields.First(r => r.Id == f.TagId)))
            .Where(p => p.Field.InputTypeId != p.Request.TypeId || p.Field.OptionListId != p.Request.OptionListId)
            .Select(p => p.Field.Id)
            .ToList();
        if (retypedIds.Count > 0)
        {
            await EnsureNotReadByRelations(retypedIds);
        }

        await using var transaction = await BeginWriteTransaction();

        var removedValues = 0;
        if (removedIds.Count > 0)
        {
            var values = await _context.Activities.Where(a => a.UserId == userId && removedIds.Contains(a.TagId)).ToListAsync();
            removedValues = values.Count;
            _context.Activities.RemoveRange(values);
            _context.Tags.RemoveRange(removed);
            await _context.SaveChangesAsync();

            // A record needs at least one value, so a record whose only values were removed goes too.
            var emptyRecords = await _context.Records
                .Where(r => r.RecordTypeId == type.Id && !_context.Activities.Any(a => a.RecordId == r.Id))
                .ToListAsync();
            _context.Records.RemoveRange(emptyRecords);
        }

        type.TagName = name;
        type.GroupId = request.GroupId;
        type.IsRepeatable = !request.OncePerDay;

        for (var i = 0; i < fields.Count; i++)
        {
            var tag = fields[i].TagId is int tagId
                ? type.RecordFields.First(f => f.Id == tagId)
                : null;
            if (tag == null)
            {
                tag = new Tag { TagName = string.Empty, UserId = userId };
                _context.Tags.Add(tag);
            }

            ApplyField(tag, type, fields[i], i, inputTypes[fields[i].TypeId]);
        }

        var droppedDefaults = await DropReminderDefaultsThatNoLongerFit(type, removedIds);

        await _context.SaveChangesAsync();
        await CommitIfOwned(transaction);

        var removedText = removed.Count > 0
            ? $"; removed {string.Join(", ", removed.Select(f => $"'{RecordFieldValues.FieldName(name, f.TagName)}'"))} with {removedValues} value(s)"
            : string.Empty;
        var droppedText = droppedDefaults.Count > 0
            ? $"; dropped pre-filled values of reminders that no longer fit: {string.Join("; ", droppedDefaults)}"
            : string.Empty;
        await _eventLogService.Log(userId, EventLogLevel.Info,
            $"Record type '{type.TagName}' updated: fields {string.Join(", ", fields.Select(f => $"'{f.Name}'"))}{removedText}{droppedText}");

        return await GetById(type.Id, userId);
    }

    public async Task Delete(int id, Guid userId)
    {
        var type = await LoadType(id, userId);
        var fieldIds = type.RecordFields.Select(f => f.Id).ToList();
        if (fieldIds.Count > 0)
        {
            await EnsureNotReadByRelations(fieldIds);
        }

        var prompting = await _context.TagTriggers
            .Where(t => t.PromptTagId == type.Id)
            .Select(t => t.Name)
            .FirstOrDefaultAsync();
        if (prompting != null)
        {
            throw new InvalidOperationException(
                $"Record type '{type.TagName}' is in use by trigger '{prompting}'. Change or delete the trigger first.");
        }

        await using var transaction = await BeginWriteTransaction();

        var values = await _context.Activities.Where(a => a.UserId == userId && fieldIds.Contains(a.TagId)).ToListAsync();
        var records = await _context.Records.Where(r => r.RecordTypeId == type.Id).ToListAsync();
        _context.Activities.RemoveRange(values);
        _context.Records.RemoveRange(records);
        _context.Tags.RemoveRange(type.RecordFields);
        _context.Tags.Remove(type);
        await _context.SaveChangesAsync();
        await CommitIfOwned(transaction);

        await _eventLogService.Log(userId, EventLogLevel.Info,
            $"Record type '{type.TagName}' deleted with {records.Count} record(s) and {values.Count} value(s)");
    }

    // The type's name is unique among the user's record types; its group is the user's own.
    private async Task<string> ValidateType(RecordTypeRequest request, Guid userId, int? typeId)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > MaxNameLength)
        {
            throw new ArgumentException($"A record type needs a name of at most {MaxNameLength} characters.");
        }

        var names = await _context.Tags
            .Where(t => t.UserId == userId && t.IsRecordType && t.Id != typeId)
            .Select(t => t.TagName)
            .ToListAsync();
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"A record type named '{name}' already exists.");
        }

        if (request.GroupId is int groupId && !await _context.TagGroups.AnyAsync(g => g.Id == groupId && g.UserId == userId))
        {
            throw new KeyNotFoundException("Tag group not found");
        }

        return name;
    }

    // Fields have unique names within the type, an input type, and an option list and unit that
    // exist. A field's tag name ("{type}: {field}") must not clash with another of the user's tags.
    private async Task<(List<RecordFieldRequest> Fields, Dictionary<int, InputType> InputTypes)> ValidateFields(
        RecordTypeRequest request, string typeName, Guid userId, Tag? existing)
    {
        var fields = request.Fields ?? [];
        if (fields.Count == 0)
        {
            throw new ArgumentException("A record type needs at least one field.");
        }

        if (fields.Count > MaxFields)
        {
            throw new ArgumentException($"A record type can have at most {MaxFields} fields.");
        }

        foreach (var field in fields)
        {
            field.Name = field.Name?.Trim() ?? string.Empty;
            if (field.Name.Length == 0 || field.Name.Length > MaxNameLength)
            {
                throw new ArgumentException($"Every field needs a name of at most {MaxNameLength} characters.");
            }

            if (field.TagId is int tagId && existing?.RecordFields.Any(f => f.Id == tagId) != true)
            {
                throw new KeyNotFoundException($"Field '{field.Name}' does not belong to this record type.");
            }

            if (field.MinValue.HasValue && field.MaxValue.HasValue && field.MinValue > field.MaxValue)
            {
                throw new ArgumentException($"The minimum of {field.Name} is above its maximum.");
            }
        }

        var duplicate = fields.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
        {
            throw new ArgumentException($"Two fields are named '{duplicate.Key}'.");
        }

        if (fields.Where(f => f.TagId != null).GroupBy(f => f.TagId).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("A field appears twice.");
        }

        var typeIds = fields.Select(f => f.TypeId).Distinct().ToList();
        var inputTypes = await _context.InputTypes.Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
        var unknownType = fields.FirstOrDefault(f => !inputTypes.ContainsKey(f.TypeId));
        if (unknownType != null)
        {
            throw new ArgumentException($"Choose a type for {unknownType.Name}.");
        }

        var listIds = fields.Where(f => f.OptionListId != null).Select(f => f.OptionListId!.Value).Distinct().ToList();
        var knownLists = await _context.TagOptionLists
            .Where(l => listIds.Contains(l.Id) && (l.UserId == userId || l.UserId == null))
            .Select(l => l.Id)
            .ToListAsync();
        if (listIds.Any(l => !knownLists.Contains(l)))
        {
            throw new KeyNotFoundException("Option list not found");
        }

        // A default is checked and stored as a value of the field would be, so the record form it
        // pre-fills can be saved as it is.
        var options = (await _context.TagOptions.Where(o => listIds.Contains(o.OptionListId)).ToListAsync())
            .ToLookup(o => o.OptionListId);
        foreach (var field in fields)
        {
            var (minValue, maxValue) = Limits(field, inputTypes[field.TypeId]);
            var asTag = new Tag
            {
                TagName = field.Name,
                UserId = userId,
                InputTypeId = field.TypeId,
                OptionListId = field.OptionListId,
                MinValue = minValue,
                MaxValue = maxValue
            };
            var fieldOptions = field.OptionListId is int listId ? options[listId].ToList() : null;
            field.DefaultValue = RecordFieldValues.Normalize(asTag, $"{field.Name} (default)", field.DefaultValue, fieldOptions);
        }

        var unitIds = fields.Where(f => f.UnitId != null).Select(f => f.UnitId!.Value).Distinct().ToList();
        var knownUnits = await _context.Units.Where(u => unitIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        if (unitIds.Any(u => !knownUnits.Contains(u)))
        {
            throw new KeyNotFoundException("Unit not found");
        }

        var ownFieldIds = existing?.RecordFields.Select(f => f.Id).ToList() ?? [];
        var otherNames = (await _context.Tags
                .Where(t => t.UserId == userId && !ownFieldIds.Contains(t.Id))
                .Select(t => t.TagName)
                .ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var clash = fields.Select(f => RecordFieldValues.TagName(typeName, f.Name)).FirstOrDefault(otherNames.Contains);
        if (clash != null)
        {
            throw new ArgumentException($"A tag named '{clash}' already exists. Rename the field or the record type.");
        }

        return (fields, inputTypes);
    }

    // A field's tag follows its record type: its name, group and position. An input type whose
    // range or step cannot be edited keeps its fixed values, as for any tag.
    private static void ApplyField(Tag tag, Tag type, RecordFieldRequest field, int order, InputType inputType)
    {
        var (minValue, maxValue) = Limits(field, inputType);
        var step = inputType.IsStepEditable ? field.Step : InputTypeDefaults.GetConstraintsForType(field.TypeId).Step;

        tag.TagName = RecordFieldValues.TagName(type.TagName, field.Name);
        tag.Description = field.Description;
        tag.InputTypeId = field.TypeId;
        tag.IsRequired = false;
        tag.IsRepeatable = true;
        tag.TimeGranularity = TimeGranularity.Exact;
        tag.IsRange = false;
        tag.UnitId = field.UnitId;
        tag.MinValue = minValue;
        tag.MaxValue = maxValue;
        tag.Step = step;
        tag.DefaultValue = field.DefaultValue;
        tag.OptionListId = field.OptionListId;
        tag.GroupId = type.GroupId;
        tag.RecordType = type;
        tag.RecordFieldOrder = order;
    }

    // A reminder's pre-filled value is checked against its field as it is now (type, option list,
    // range). One that no longer fits is dropped, so the reminder's form starts with the field's own
    // default instead of a value it can't save. A removed field's values go with its tag (cascade).
    private async Task<List<string>> DropReminderDefaultsThatNoLongerFit(Tag type, List<int> removedIds)
    {
        var kept = type.RecordFields.Where(f => f.Id > 0 && !removedIds.Contains(f.Id)).ToList();
        var fieldIds = kept.Select(f => f.Id).ToList();
        var defaults = await _context.ReminderFieldDefaults
            .Include(d => d.Reminder)
            .Where(d => fieldIds.Contains(d.FieldTagId))
            .ToListAsync();
        if (defaults.Count == 0)
        {
            return [];
        }

        var listIds = kept.Where(f => f.OptionListId != null).Select(f => f.OptionListId!.Value).Distinct().ToList();
        var options = (await _context.TagOptions.Where(o => listIds.Contains(o.OptionListId)).ToListAsync())
            .ToLookup(o => o.OptionListId);

        var dropped = new List<string>();
        foreach (var value in defaults)
        {
            var field = kept.First(f => f.Id == value.FieldTagId);
            var fieldOptions = field.OptionListId is int listId ? options[listId].ToList() : null;
            var (stored, problem) = RecordFieldValues.Check(field, RecordFieldValues.FieldName(type.TagName, field.TagName), value.Value, fieldOptions);
            if (stored == null)
            {
                _context.ReminderFieldDefaults.Remove(value);
                dropped.Add($"'{value.Reminder?.Title}': {problem}");
            }
            else
            {
                value.Value = stored;
            }
        }

        return dropped;
    }

    private static (double? MinValue, double? MaxValue) Limits(RecordFieldRequest field, InputType inputType)
    {
        var constraints = InputTypeDefaults.GetConstraintsForType(field.TypeId);

        return (inputType.IsMinimumEditable ? field.MinValue : constraints.MinValue,
            inputType.IsMaximumEditable ? field.MaxValue : constraints.MaxValue);
    }

    // A field a rule, a check or a trigger reads stays until it is changed or deleted (the
    // database would refuse it anyway: Restrict), as for any tag.
    private async Task EnsureNotReadByRelations(List<int> tagIds)
    {
        var use = await _context.TagRuleSources
            .Where(s => tagIds.Contains(s.SourceTagId))
            .Select(s => new { RuleName = s.Rule!.Name, s.SourceTag!.TagName })
            .FirstOrDefaultAsync();
        if (use != null)
        {
            throw new InvalidOperationException(
                $"Field '{use.TagName}' is in use by rule '{use.RuleName}'. Change or delete the rule first.");
        }

        var check = await _context.TagChecks
            .Where(c => tagIds.Contains(c.IfTagId) || tagIds.Contains(c.ThenTagId))
            .Select(c => new { c.Name, c.IfTagId, IfName = c.IfTag!.TagName, ThenName = c.ThenTag!.TagName })
            .FirstOrDefaultAsync();
        if (check != null)
        {
            var field = tagIds.Contains(check.IfTagId) ? check.IfName : check.ThenName;
            throw new InvalidOperationException(
                $"Field '{field}' is in use by check '{check.Name}'. Change or delete the check first.");
        }

        var trigger = await _context.TagTriggers
            .Where(t => tagIds.Contains(t.IfTagId))
            .Select(t => new { t.Name, FieldName = t.IfTag!.TagName })
            .FirstOrDefaultAsync();
        if (trigger != null)
        {
            throw new InvalidOperationException(
                $"Field '{trigger.FieldName}' is in use by trigger '{trigger.Name}'. Change or delete the trigger first.");
        }
    }

    private async Task<Dictionary<int, int>> ValueCounts(Guid userId)
    {
        return await _context.Activities
            .Where(a => a.UserId == userId && a.RecordId != null)
            .GroupBy(a => a.TagId)
            .Select(g => new { TagId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(c => c.TagId, c => c.Count);
    }

    private IQueryable<Tag> TypesWithFields()
    {
        return _context.Tags
            .Where(t => t.IsRecordType)
            .Include(t => t.Group)
            .Include(t => t.RecordFields).ThenInclude(f => f.Unit);
    }

    private async Task<Tag> LoadType(int id, Guid userId)
    {
        return await TypesWithFields().FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId)
            ?? throw new KeyNotFoundException("Record type not found");
    }

    private async Task<IDbContextTransaction?> BeginWriteTransaction()
    {
        return _context.Database.IsRelational() && _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
    }

    private static async Task CommitIfOwned(IDbContextTransaction? transaction)
    {
        if (transaction != null)
        {
            await transaction.CommitAsync();
        }
    }

    private static RecordTypeResponse MapToResponse(Tag type, int recordCount, IReadOnlyDictionary<int, int> valueCounts)
    {
        return new RecordTypeResponse
        {
            Id = type.Id,
            Name = type.TagName,
            GroupId = type.GroupId,
            GroupName = type.Group?.Name,
            OncePerDay = !type.IsRepeatable,
            RecordCount = recordCount,
            Fields = type.RecordFields
                .OrderBy(f => f.RecordFieldOrder)
                .ThenBy(f => f.Id)
                .Select(f => new RecordFieldResponse
                {
                    TagId = f.Id,
                    Name = RecordFieldValues.FieldName(type.TagName, f.TagName),
                    TagName = f.TagName,
                    Description = f.Description,
                    InputTypeId = f.InputTypeId,
                    UnitId = f.UnitId,
                    UnitSymbol = f.Unit?.Symbol,
                    MinValue = f.MinValue,
                    MaxValue = f.MaxValue,
                    Step = f.Step,
                    DefaultValue = f.DefaultValue,
                    OptionListId = f.OptionListId,
                    Order = f.RecordFieldOrder ?? 0,
                    ValueCount = valueCounts.GetValueOrDefault(f.Id)
                })
                .ToList()
        };
    }
}
