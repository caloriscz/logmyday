using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Domain.Constants;
using LogMyDay.Domain.Entities;
using LogMyDay.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LogMyDay.Api.Application.Services;

public class BackupService : IBackupService
{
    private readonly LogMyDayDbContext _context;
    private readonly ILogger<BackupService> _logger;
    private readonly ITagRuleEngine _tagRuleEngine;

    public BackupService(LogMyDayDbContext context, ILogger<BackupService> logger, ITagRuleEngine? tagRuleEngine = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tagRuleEngine = tagRuleEngine ?? new TagRuleEngine(context);
    }

    // Tag Activity Relations rules travel by tag name. An active rule's calculated values are not
    // exported: after an import they are recomputed from the restored sources. A paused rule no
    // longer follows its sources, so its values travel with it and are restored as they are.
    private async Task<List<TagRuleBackup>> ExportTagRulesAsync(Guid? userId)
    {
        var rules = await _context.TagRules
            .Where(r => userId == null || r.UserId == userId)
            .OrderBy(r => r.Name)
            .Select(r => new
            {
                r.Id,
                Backup = new TagRuleBackup
                {
                    Name = r.Name,
                    Template = r.Template,
                    AggregateKind = r.AggregateKind,
                    TargetTagName = r.TargetTag!.TagName,
                    IgnoreZero = r.IgnoreZero,
                    IsEnabled = r.IsEnabled,
                    EffectiveFrom = r.EffectiveFrom,
                    DateCreated = r.DateCreated,
                    Sources = r.Sources
                        .OrderBy(s => s.Id)
                        .Select(s => new TagRuleSourceBackup { SourceTagName = s.SourceTag!.TagName, Factor = s.Factor })
                        .ToList(),
                    Cases = r.Cases
                        .OrderBy(c => c.SortOrder)
                        .Select(c => new TagRuleCaseBackup { Operator = c.Operator, Operand = c.Operand, ResultValue = c.ResultValue })
                        .ToList()
                }
            })
            .ToListAsync();

        var pausedIds = rules.Where(r => !r.Backup.IsEnabled).Select(r => r.Id).ToList();
        var pausedValues = (await _context.Activities
                .Where(a => a.RuleId != null && pausedIds.Contains(a.RuleId.Value))
                .Select(a => new { RuleId = a.RuleId!.Value, a.DateStarted, a.Description })
                .ToListAsync())
            .ToLookup(v => v.RuleId);

        foreach (var rule in rules.Where(r => !r.Backup.IsEnabled))
        {
            rule.Backup.Values = pausedValues[rule.Id]
                .OrderBy(v => v.DateStarted)
                .Select(v => new TagRuleValueBackup { Date = DateOnly.FromDateTime(v.DateStarted), Value = v.Description ?? string.Empty })
                .ToList();
        }

        return rules.Select(r => r.Backup).ToList();
    }

    // Checks travel by tag name, like rule sources. They write nothing, so there are no values to
    // carry.
    private async Task<List<TagCheckBackup>> ExportTagChecksAsync(Guid? userId)
    {
        return await _context.TagChecks
            .Where(c => userId == null || c.UserId == userId)
            .OrderBy(c => c.Name)
            .Select(c => new TagCheckBackup
            {
                Name = c.Name,
                Severity = c.Severity,
                IsEnabled = c.IsEnabled,
                IfTagName = c.IfTag!.TagName,
                IfOperator = c.IfOperator,
                IfOperand = c.IfOperand,
                ThenTagName = c.ThenTag!.TagName,
                ThenOperator = c.ThenOperator,
                ThenOperand = c.ThenOperand,
                DateCreated = c.DateCreated
            })
            .ToListAsync();
    }

    // Restores checks by tag name with the same conditions as creating one. A check whose tags are
    // missing or no longer fit is skipped with a warning; one whose name the user already has is
    // skipped quietly, so importing a backup twice does not double the checks. Nothing is
    // evaluated here: checks are read on request.
    private async Task ImportTagChecksAsync(List<TagCheckBackup> checks, BackupImportResult result, Guid? userId)
    {
        if (checks.Count == 0)
        {
            return;
        }

        var tagsByName = (await _context.Tags
                .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
                .ToListAsync())
            .GroupBy(t => t.TagName)
            .ToDictionary(g => g.Key, g => g.First());
        var existingNames = (await _context.TagChecks
                .Where(c => userId == null || c.UserId == userId)
                .Select(c => c.Name)
                .ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var optionsByList = new Dictionary<int, List<TagOption>>();

        async Task<List<TagOption>?> OptionsOf(Tag tag)
        {
            if (tag.OptionListId is not int listId)
            {
                return null;
            }

            if (!optionsByList.TryGetValue(listId, out var options))
            {
                optionsByList[listId] = options = await _context.TagOptions.Where(o => o.OptionListId == listId).ToListAsync();
            }

            return options;
        }

        foreach (var backup in checks)
        {
            var name = backup.Name?.Trim() ?? string.Empty;
            if (existingNames.Contains(name))
            {
                result.Statistics.TagChecksSkipped++;
                continue;
            }

            tagsByName.TryGetValue(backup.IfTagName, out var ifTag);
            tagsByName.TryGetValue(backup.ThenTagName, out var thenTag);
            string? reason = null;
            (string? IfOperand, string? ThenOperand) operands = default;
            if (name.Length == 0 || name.Length > TagCheckValidator.MaxNameLength)
            {
                reason = "its name is empty or too long";
            }
            else if (ifTag == null || thenTag == null)
            {
                reason = $"tag '{(ifTag == null ? backup.IfTagName : backup.ThenTagName)}' is missing";
            }
            else
            {
                try
                {
                    operands = TagCheckValidator.Validate(backup.Severity, backup.IfOperator, backup.IfOperand,
                        backup.ThenOperator, backup.ThenOperand, ifTag, thenTag, await OptionsOf(ifTag), await OptionsOf(thenTag));
                }
                catch (ArgumentException ex)
                {
                    reason = ex.Message;
                }
            }

            if (reason != null || ifTag == null || thenTag == null)
            {
                result.Statistics.TagChecksSkipped++;
                result.Warnings.Add($"Check '{backup.Name}' was not restored: {reason}");
                continue;
            }

            var now = DateTime.UtcNow;
            _context.TagChecks.Add(new TagCheck
            {
                UserId = userId ?? ifTag.UserId ?? Guid.Empty,
                Name = name,
                Severity = backup.Severity,
                IsEnabled = backup.IsEnabled,
                IfTagId = ifTag.Id,
                IfOperator = backup.IfOperator,
                IfOperand = operands.IfOperand,
                ThenTagId = thenTag.Id,
                ThenOperator = backup.ThenOperator,
                ThenOperand = operands.ThenOperand,
                DateCreated = backup.DateCreated == default ? now : backup.DateCreated,
                DateUpdated = now
            });
            existingNames.Add(name);
            result.Statistics.TagChecksImported++;
        }

        await _context.SaveChangesAsync();
    }

    // Triggers travel by tag name like checks. The reminders they created are passing nudges and
    // are not carried.
    private async Task<List<TagTriggerBackup>> ExportTagTriggersAsync(Guid? userId)
    {
        return await _context.TagTriggers
            .Where(t => userId == null || t.UserId == userId)
            .OrderBy(t => t.Name)
            .Select(t => new TagTriggerBackup
            {
                Name = t.Name,
                IsEnabled = t.IsEnabled,
                IfTagName = t.IfTag!.TagName,
                IfOperator = t.IfOperator,
                IfOperand = t.IfOperand,
                PromptTagName = t.PromptTag!.TagName,
                Timing = t.Timing,
                OffsetMinutes = t.OffsetMinutes,
                AtTime = t.AtTime,
                DateCreated = t.DateCreated
            })
            .ToListAsync();
    }

    // Restores triggers by tag name with the same conditions as creating one, like checks: one
    // whose tags are missing or no longer fit is skipped with a warning, one whose name the user
    // already has is skipped quietly. Nothing fires here; triggers act on later saves only.
    private async Task ImportTagTriggersAsync(List<TagTriggerBackup> triggers, BackupImportResult result, Guid? userId)
    {
        if (triggers.Count == 0)
        {
            return;
        }

        // A prompted tag may be a record type, so record types are looked up too; the validator
        // refuses one as the watched tag.
        var tagsByName = (await _context.Tags
                .Where(t => userId == null || t.UserId == userId)
                .ToListAsync())
            .GroupBy(t => t.TagName)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.IsRecordType).First());
        var existingNames = (await _context.TagTriggers
                .Where(t => userId == null || t.UserId == userId)
                .Select(t => t.Name)
                .ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var backup in triggers)
        {
            var name = backup.Name?.Trim() ?? string.Empty;
            if (existingNames.Contains(name))
            {
                result.Statistics.TagTriggersSkipped++;
                continue;
            }

            tagsByName.TryGetValue(backup.IfTagName, out var ifTag);
            tagsByName.TryGetValue(backup.PromptTagName, out var promptTag);
            string? reason = null;
            string? ifOperand = null;
            if (name.Length == 0 || name.Length > TagTriggerValidator.MaxNameLength)
            {
                reason = "its name is empty or too long";
            }
            else if (ifTag == null || promptTag == null)
            {
                reason = $"tag '{(ifTag == null ? backup.IfTagName : backup.PromptTagName)}' is missing";
            }
            else
            {
                try
                {
                    var options = ifTag.OptionListId is int listId
                        ? await _context.TagOptions.Where(o => o.OptionListId == listId).ToListAsync()
                        : null;
                    ifOperand = TagTriggerValidator.Validate(backup.IfOperator, backup.IfOperand, ifTag, promptTag, options,
                        backup.Timing, backup.OffsetMinutes, backup.AtTime);
                }
                catch (ArgumentException ex)
                {
                    reason = ex.Message;
                }
            }

            if (reason != null || ifTag == null || promptTag == null)
            {
                result.Statistics.TagTriggersSkipped++;
                result.Warnings.Add($"Trigger '{backup.Name}' was not restored: {reason}");
                continue;
            }

            var now = DateTime.UtcNow;
            _context.TagTriggers.Add(new TagTrigger
            {
                UserId = userId ?? ifTag.UserId ?? Guid.Empty,
                Name = name,
                IsEnabled = backup.IsEnabled,
                IfTagId = ifTag.Id,
                IfOperator = backup.IfOperator,
                IfOperand = ifOperand,
                PromptTagId = promptTag.Id,
                Timing = backup.Timing,
                OffsetMinutes = backup.Timing == LogMyDay.Domain.Enums.TagTriggerTiming.AfterEntry ? backup.OffsetMinutes : null,
                AtTime = backup.Timing == LogMyDay.Domain.Enums.TagTriggerTiming.AtTime ? backup.AtTime : null,
                DateCreated = backup.DateCreated == default ? now : backup.DateCreated,
                DateUpdated = now
            });
            existingNames.Add(name);
            result.Statistics.TagTriggersImported++;
        }

        await _context.SaveChangesAsync();
    }

    // Clearing triggers takes their reminders still to come with them; done ones stay as history
    // without the link, as when a trigger is deleted.
    private async Task<int> RemoveTagTriggersAsync(Guid? userId)
    {
        var triggers = await _context.TagTriggers
            .Where(t => userId == null || t.UserId == userId)
            .ToListAsync();
        if (triggers.Count == 0)
        {
            return 0;
        }

        var ids = triggers.Select(t => t.Id).ToList();
        var reminders = await _context.Reminders
            .Include(r => r.Days)
            .Where(r => r.TriggerId != null && ids.Contains(r.TriggerId.Value))
            .ToListAsync();
        foreach (var reminder in reminders)
        {
            if (reminder.Days.Any(d => d.IsDone))
            {
                reminder.TriggerId = null;
                reminder.TriggerDay = null;
            }
            else
            {
                _context.Reminders.Remove(reminder);
            }
        }

        _context.TagTriggers.RemoveRange(triggers);

        return triggers.Count;
    }

    // Record types travel whole: their fields' definitions and their records with values by field
    // name. Field tags and record values are left out of the tag and activity lists.
    private async Task<List<RecordTypeBackup>> ExportRecordTypesAsync(Guid? userId)
    {
        var types = await _context.Tags
            .AsNoTracking()
            .Include(t => t.Group)
            .Include(t => t.RecordFields).ThenInclude(f => f.InputType)
            .Include(t => t.RecordFields).ThenInclude(f => f.Unit)
            .Include(t => t.RecordFields).ThenInclude(f => f.OptionList)
            .Include(t => t.RecordFields).ThenInclude(f => f.ColorScheme)
            .Where(t => t.IsRecordType && (userId == null || t.UserId == userId))
            .OrderBy(t => t.TagName)
            .ToListAsync();
        var typeIds = types.Select(t => t.Id).ToList();
        var records = (await _context.Records
                .AsNoTracking()
                .Include(r => r.Values)
                .Where(r => typeIds.Contains(r.RecordTypeId))
                .OrderBy(r => r.DateStarted)
                .ThenBy(r => r.Id)
                .ToListAsync())
            .ToLookup(r => r.RecordTypeId);

        return types.Select(t =>
        {
            var fields = t.RecordFields.OrderBy(f => f.RecordFieldOrder).ThenBy(f => f.Id).ToList();
            var names = fields.ToDictionary(f => f.Id, f => RecordFieldValues.FieldName(t.TagName, f.TagName));

            return new RecordTypeBackup
            {
                Name = t.TagName,
                GroupName = t.Group?.Name,
                OncePerDay = !t.IsRepeatable,
                Fields = fields.Select(f => new RecordFieldBackup
                {
                    Name = names[f.Id],
                    Description = f.Description,
                    InputTypeName = f.InputType?.Name,
                    UnitKey = f.Unit?.Key,
                    MinValue = f.MinValue,
                    MaxValue = f.MaxValue,
                    Step = f.Step,
                    DefaultValue = f.DefaultValue,
                    OptionListKey = f.OptionList?.Name,
                    ColorSchemeName = f.ColorScheme?.Name
                }).ToList(),
                Records = records[t.Id].Select(r => new RecordBackup
                {
                    DateStarted = r.DateStarted,
                    DateCreated = r.DateCreated,
                    Values = r.Values
                        .Where(v => names.ContainsKey(v.TagId))
                        .Select(v => new RecordValueBackup { FieldName = names[v.TagId], Value = v.Description ?? string.Empty })
                        .ToList()
                }).ToList()
            };
        }).ToList();
    }

    // A record type restores with its fields and records, unless one of that name already exists
    // or a field's tag name is taken; then it is skipped with a warning (its records would be
    // duplicates or land on another tag). Values naming no field of the type are left out.
    private async Task ImportRecordTypesAsync(List<RecordTypeBackup> recordTypes, BackupImportResult result, Guid? userId)
    {
        if (recordTypes.Count == 0)
        {
            return;
        }

        var owner = userId ?? Guid.Empty;
        var existingTypes = (await _context.Tags.Where(t => t.IsRecordType && (userId == null || t.UserId == userId)).Select(t => t.TagName).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tagNames = (await _context.Tags.Where(t => userId == null || t.UserId == userId).Select(t => t.TagName).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = (await _context.TagGroups.Where(g => userId == null || g.UserId == userId).ToListAsync())
            .GroupBy(g => g.Name)
            .ToDictionary(g => g.Key, g => g.First().Id);
        var inputTypes = await _context.InputTypes.ToDictionaryAsync(t => t.Name, t => t.Id);
        var units = await _context.Units.ToDictionaryAsync(u => u.Key, u => u.Id);
        var optionLists = (await _context.TagOptionLists.Where(l => userId == null || l.UserId == userId).ToListAsync())
            .GroupBy(l => l.Name)
            .ToDictionary(g => g.Key, g => g.First().Id);
        var colorSchemes = await ColorSchemeIdsByName(userId);

        foreach (var backup in recordTypes)
        {
            if (string.IsNullOrWhiteSpace(backup.Name) || existingTypes.Contains(backup.Name))
            {
                result.Statistics.RecordTypesSkipped++;
                result.Warnings.Add($"Record type '{backup.Name}' was not restored: a record type of that name already exists.");
                continue;
            }

            var clash = backup.Fields.Select(f => RecordFieldValues.TagName(backup.Name, f.Name)).FirstOrDefault(tagNames.Contains);
            if (clash != null || backup.Fields.Count == 0)
            {
                result.Statistics.RecordTypesSkipped++;
                result.Warnings.Add(clash != null
                    ? $"Record type '{backup.Name}' was not restored: a tag named '{clash}' already exists."
                    : $"Record type '{backup.Name}' was not restored: it has no fields.");
                continue;
            }

            var type = new Tag
            {
                TagName = backup.Name,
                UserId = owner,
                IsRecordType = true,
                GroupId = backup.GroupName != null && groups.TryGetValue(backup.GroupName, out var groupId) ? groupId : null,
                IsRepeatable = !backup.OncePerDay
            };
            _context.Tags.Add(type);

            var fields = new Dictionary<string, Tag>(StringComparer.Ordinal);
            for (var i = 0; i < backup.Fields.Count; i++)
            {
                var field = backup.Fields[i];
                int? inputTypeId = field.InputTypeName != null && inputTypes.TryGetValue(field.InputTypeName, out var typeId) ? typeId : null;
                int? optionListId = field.OptionListKey != null && optionLists.TryGetValue(field.OptionListKey, out var listId) ? listId : null;
                var tag = new Tag
                {
                    TagName = RecordFieldValues.TagName(backup.Name, field.Name),
                    Description = field.Description,
                    InputTypeId = inputTypeId,
                    TimeGranularity = Domain.Enums.TimeGranularity.Exact,
                    IsRepeatable = true,
                    UnitId = field.UnitKey != null && units.TryGetValue(field.UnitKey, out var unitId) ? unitId : null,
                    MinValue = field.MinValue,
                    MaxValue = field.MaxValue,
                    Step = field.Step,
                    DefaultValue = field.DefaultValue,
                    OptionListId = optionListId,
                    ColorSchemeId = field.ColorSchemeName != null && colorSchemes.TryGetValue(field.ColorSchemeName, out var schemeId) ? schemeId : null,
                    GroupId = type.GroupId,
                    UserId = owner,
                    RecordType = type,
                    RecordFieldOrder = i
                };
                _context.Tags.Add(tag);
                fields[field.Name] = tag;
                tagNames.Add(tag.TagName);
            }

            foreach (var recordBackup in backup.Records)
            {
                var values = recordBackup.Values
                    .Where(v => fields.ContainsKey(v.FieldName) && !string.IsNullOrWhiteSpace(v.Value))
                    .GroupBy(v => v.FieldName)
                    .Select(g => g.First())
                    .ToList();
                if (values.Count == 0)
                {
                    continue;
                }

                _context.Records.Add(new Record
                {
                    UserId = owner,
                    RecordType = type,
                    DateStarted = recordBackup.DateStarted,
                    DateCreated = recordBackup.DateCreated == default ? DateTime.UtcNow : recordBackup.DateCreated,
                    Values = values.Select(v => new Activity
                    {
                        UserId = owner,
                        Tag = fields[v.FieldName],
                        DateStarted = recordBackup.DateStarted,
                        DateCreated = recordBackup.DateCreated == default ? DateTime.UtcNow : recordBackup.DateCreated,
                        Description = v.Value
                    }).ToList()
                });
                result.Statistics.RecordsImported++;
            }

            existingTypes.Add(type.TagName);
            result.Statistics.RecordTypesImported++;
        }

        await _context.SaveChangesAsync();
    }

    // Restores rules by tag name with the same conditions as creating one: tag types that fit the
    // template, cases checked against the tags they now name, the target is not a source, has no
    // logged values and belongs to no other rule, and no rule feeds another. A rule that does not
    // fit is skipped with a warning. Nothing is calculated here.
    private async Task<List<TagRule>> ImportTagRulesAsync(List<TagRuleBackup> rules, BackupImportResult result, Guid? userId)
    {
        var imported = new List<TagRule>();
        if (rules.Count == 0)
        {
            return imported;
        }

        var tags = await _context.Tags
            .Where(t => userId == null || t.UserId == userId)
            .ToListAsync();
        var tagsByName = tags.GroupBy(t => t.TagName).ToDictionary(g => g.Key, g => g.First());
        var claimedTargets = await _context.TagRules.Select(r => r.TargetTagId).ToHashSetAsync();
        // Triggers restored later refuse a computed prompt tag themselves; these are the ones
        // already in the account.
        var promptedTags = await _context.TagTriggers.Select(t => t.PromptTagId).ToHashSetAsync();
        var pausedValues = new List<(TagRule Rule, List<TagRuleValueBackup> Values)>();

        foreach (var backup in rules)
        {
            var (reason, cases) = await RejectRule(backup, tagsByName, claimedTargets, promptedTags);
            if (reason != null)
            {
                result.Statistics.TagRulesSkipped++;
                result.Warnings.Add($"Rule '{backup.Name}' was not restored: {reason}");
                continue;
            }

            var target = tagsByName[backup.TargetTagName];
            var now = DateTime.UtcNow;
            var rule = new TagRule
            {
                UserId = userId ?? target.UserId ?? Guid.Empty,
                Name = backup.Name,
                TargetTagId = target.Id,
                Template = backup.Template,
                AggregateKind = backup.Template == Domain.Enums.TagRuleTemplate.Aggregate ? backup.AggregateKind : null,
                IgnoreZero = backup.IgnoreZero,
                IsEnabled = backup.IsEnabled,
                EffectiveFrom = backup.EffectiveFrom,
                DateCreated = backup.DateCreated == default ? now : backup.DateCreated,
                DateUpdated = now,
                Sources = backup.Sources
                    .Select(s => new TagRuleSource { SourceTagId = tagsByName[s.SourceTagName].Id, Factor = s.Factor })
                    .ToList(),
                Cases = cases
            };

            target.IsComputed = true;
            claimedTargets.Add(target.Id);
            _context.TagRules.Add(rule);
            imported.Add(rule);
            result.Statistics.TagRulesImported++;

            if (!backup.IsEnabled)
            {
                pausedValues.Add((rule, backup.Values));
            }
        }

        await _context.SaveChangesAsync();

        // A paused rule keeps the values it had; they are restored as they are, now that the rule
        // has its id.
        foreach (var (rule, values) in pausedValues)
        {
            foreach (var value in values.GroupBy(v => v.Date).Select(g => g.First()))
            {
                _context.Activities.Add(new Activity
                {
                    UserId = rule.UserId,
                    TagId = rule.TargetTagId,
                    RuleId = rule.Id,
                    DateStarted = value.Date.ToDateTime(TimeOnly.MinValue),
                    DateCreated = DateTime.UtcNow,
                    Description = value.Value,
                    WindowKey = value.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                });
                result.Statistics.TagRuleValuesComputed++;
            }
        }

        if (pausedValues.Count > 0)
        {
            await _context.SaveChangesAsync();
        }

        return imported;
    }

    private async Task<(string? Reason, List<TagRuleCase> Cases)> RejectRule(TagRuleBackup backup, Dictionary<string, Tag> tagsByName, HashSet<int> claimedTargets, HashSet<int> promptedTags)
    {
        var noCases = new List<TagRuleCase>();
        if (!Enum.IsDefined(backup.Template)
            || (backup.AggregateKind is Domain.Enums.TagRuleAggregateKind kind && !Enum.IsDefined(kind)))
        {
            return ("it uses a rule type this version does not know", noCases);
        }

        if (!tagsByName.TryGetValue(backup.TargetTagName, out var target))
        {
            return ($"its tag '{backup.TargetTagName}' is missing", noCases);
        }

        if (!TagRuleInputTypes.FitsTarget(backup.Template, target.InputTypeId, target.OptionListId != null))
        {
            return ($"'{target.TagName}' cannot hold this rule's results", noCases);
        }

        if (target.IsComputed || claimedTargets.Contains(target.Id))
        {
            return ($"'{target.TagName}' already belongs to another rule", noCases);
        }

        if (target.RecordTypeId != null)
        {
            return ($"'{target.TagName}' is a field of a record type", noCases);
        }

        if (promptedTags.Contains(target.Id))
        {
            return ($"'{target.TagName}' is the tag a trigger reminds you to log", noCases);
        }

        if (backup.Sources.Count == 0)
        {
            return ("it has no source tags", noCases);
        }

        var conditional = backup.Template == Domain.Enums.TagRuleTemplate.Conditional;
        if (conditional && backup.Sources.Count != 1)
        {
            return ("a conditional rule needs exactly one source tag", noCases);
        }

        if (backup.Template == Domain.Enums.TagRuleTemplate.Aggregate && backup.AggregateKind == null)
        {
            return ("it has no aggregate kind", noCases);
        }

        foreach (var source in backup.Sources)
        {
            if (!tagsByName.TryGetValue(source.SourceTagName, out var tag))
            {
                return ($"its source tag '{source.SourceTagName}' is missing", noCases);
            }

            if (tag.Id == target.Id || tag.IsComputed || !double.IsFinite(source.Factor)
                || !TagRuleInputTypes.FitsSource(backup.Template, backup.AggregateKind, tag.InputTypeId))
            {
                return ($"its source '{source.SourceTagName}' cannot be used", noCases);
            }
        }

        if (backup.Sources.Select(s => s.SourceTagName).Distinct().Count() != backup.Sources.Count)
        {
            return ("a source tag appears twice", noCases);
        }

        var cases = noCases;
        if (conditional)
        {
            // The tags are matched by name, so they may have another type or option list than
            // where the backup was made: the cases must fit the tags they name now.
            var sourceTag = tagsByName[backup.Sources[0].SourceTagName];
            try
            {
                cases = TagRuleCaseValidator.Validate(
                    backup.Cases.Select(c => new TagRuleCaseRequest { Operator = c.Operator, Operand = c.Operand, ResultValue = c.ResultValue }).ToList(),
                    backup.IgnoreZero, sourceTag, target, await OptionsOf(sourceTag), await OptionsOf(target));
            }
            catch (ArgumentException ex)
            {
                return (ex.Message, noCases);
            }
        }

        if (await _context.Activities.AnyAsync(a => a.TagId == target.Id))
        {
            return ($"'{target.TagName}' has logged values of its own", noCases);
        }

        return (null, cases);
    }

    private async Task<List<TagOption>?> OptionsOf(Tag tag)
    {
        return tag.OptionListId is int listId
            ? await _context.TagOptions.Where(o => o.OptionListId == listId).ToListAsync()
            : null;
    }

    // The separate step after the import is committed: every restored, enabled rule is recomputed
    // over its active range from the restored source values, one month per transaction. Source
    // rows were inserted directly, so nothing was evaluated during the import itself.
    private async Task RecomputeImportedRulesAsync(List<TagRule> rules, BackupImportResult result)
    {
        var until = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        foreach (var rule in rules.Where(r => r.IsEnabled))
        {
            try
            {
                var loaded = await _context.TagRules
                    .Include(r => r.Sources).ThenInclude(s => s.SourceTag)
                    .Include(r => r.Cases)
                    .Include(r => r.TargetTag)
                    .FirstAsync(r => r.Id == rule.Id);
                var from = loaded.EffectiveFrom <= until ? loaded.EffectiveFrom : until;
                var computed = await _tagRuleEngine.Recompute(loaded, from, until);
                result.Statistics.TagRuleValuesComputed += computed.Created + computed.Updated;
            }
            catch (Exception ex)
            {
                // Drop the failed month's unsaved changes, or the next rule's save would retry
                // them and fail as well.
                _context.ChangeTracker.Clear();
                _logger.LogError(ex, "Recomputing restored rule {RuleId} failed", rule.Id);
                result.Warnings.Add($"Rule '{rule.Name}' was restored but its values could not be calculated: {ex.Message}. Use 'Past days' on the Rules page.");
            }
        }
    }

    public async Task<BackupData> ExportDataAsync(Guid? userId = null)
    {
        _logger.LogInformation("Starting data export");

        try
        {
            // Export InputTypes (no user filtering needed as they're global)
            var inputTypes = await _context.InputTypes
                .Select(it => new InputTypeBackup
                {
                    Name = it.Name
                })
                .ToListAsync();

            // Export Patterns (no user filtering needed as they're global)
            var patterns = await _context.Patterns
                .Select(p => new PatternBackup
                {
                    Name = p.Name,
                    PatternValue = p.PatternValue,
                    Description = p.Description
                })
                .ToListAsync();

            // Export Units (global, no user filtering - include all units)
            var units = await _context.Units
                .Include(u => u.Quantity)
                .Select(u => new UnitBackup
                {
                    Key = u.Key,
                    Symbol = u.Symbol,
                    AToBase = u.AToBase,
                    BToBase = u.BToBase,
                    Decimals = u.Decimals,
                    QuantityKey = u.Quantity != null ? u.Quantity.Key : null
                })
                .ToListAsync();

            // Export TagOptionLists with user filtering
            var tagOptionListsQuery = _context.TagOptionLists.AsQueryable();
            if (userId.HasValue)
            {
                tagOptionListsQuery = tagOptionListsQuery.Where(ol => ol.UserId == userId);
            }

            var tagOptionLists = await tagOptionListsQuery
                .Select(ol => new TagOptionListBackup
                {
                    Name = ol.Name
                })
                .ToListAsync();

            // Export TagOptions with user filtering (via TagOptionList)
            var tagOptionsQuery = _context.TagOptions
                .Include(to => to.OptionList)
                .AsQueryable();
            
            if (userId.HasValue)
            {
                tagOptionsQuery = tagOptionsQuery.Where(to => to.OptionList != null && to.OptionList.UserId == userId);
            }

            var tagOptions = await tagOptionsQuery
                .Select(to => new TagOptionBackup
                {
                    Value = to.Value,
                    DisplayName = to.DisplayName,
                    TagOptionListKey = to.OptionList != null ? to.OptionList.Name : string.Empty
                })
                .ToListAsync();

            // Export Tags with user filtering
            var tagsQuery = _context.Tags
                .Include(t => t.InputType)
                .Include(t => t.Pattern)
                .Include(t => t.Unit)
                .Include(t => t.OptionList)
                .Include(t => t.Group)
                .AsQueryable();

            if (userId.HasValue)
            {
                tagsQuery = tagsQuery.Where(t => t.UserId == userId);
            }

            // Record types and their fields travel as record types.
            tagsQuery = tagsQuery.Where(t => t.RecordTypeId == null && !t.IsRecordType);

            var tags = await tagsQuery
                .Select(t => new TagBackup
                {
                    TagName = t.TagName,
                    Description = t.Description,
                    InputTypeName = t.InputType != null ? t.InputType.Name : null,
                    IsRequired = t.IsRequired,
                    TimeGranularity = t.TimeGranularity,
                    IsRepeatable = t.IsRepeatable,
                    IsRange = t.IsRange,
                    PatternName = t.Pattern != null ? t.Pattern.Name : null,
                    UnitKey = t.Unit != null ? t.Unit.Key : null,
                    UnitSymbol = t.Unit != null ? t.Unit.Symbol : null,
                    MinValue = t.MinValue,
                    MaxValue = t.MaxValue,
                    Step = t.Step,
                    DefaultValue = t.DefaultValue,
                    OptionListKey = t.OptionList != null ? t.OptionList.Name : null,
                    GroupName = t.Group != null ? t.Group.Name : null,
                    ColorSchemeName = t.ColorScheme != null ? t.ColorScheme.Name : null
                })
                .ToListAsync();

            // Export TagGroups with user filtering
            var tagGroupsQuery = _context.TagGroups.AsQueryable();
            if (userId.HasValue)
            {
                tagGroupsQuery = tagGroupsQuery.Where(g => g.UserId == userId);
            }

            var tagGroups = await tagGroupsQuery
                .Select(g => new TagGroupBackup
                {
                    Name = g.Name,
                    Description = g.Description,
                    DisplayOrder = g.DisplayOrder,
                    DateCreated = g.DateCreated
                })
                .ToListAsync();

            // Export Activities with user filtering. Rows generated by a Tag Activity Relations rule
            // are not exported: they are recomputed from their sources. Record values travel with
            // their records.
            var activitiesQuery = _context.Activities
                .Include(a => a.Tag)
                .Where(a => a.RuleId == null && a.RecordId == null && a.Tag.RecordTypeId == null)
                .AsQueryable();

            if (userId.HasValue)
            {
                activitiesQuery = activitiesQuery.Where(a => a.UserId == userId);
            }

            var activities = await activitiesQuery
                .OrderBy(a => a.Tag.TagName)
                .ThenBy(a => a.DateStarted)
                .Select(a => new ActivityBackup
                {
                    DateCreated = a.DateCreated,
                    DateStarted = a.DateStarted,
                    DateFinished = a.DateFinished,
                    Description = a.Description,
                    TagName = a.Tag.TagName
                })
                .ToListAsync();

            var totalActivities = activities.Count;
            activities = CompressActivitiesToStreaks(activities);

            // Export ScanMappings with user filtering
            var scanMappingsQuery = _context.ScanMappings
                .Include(sm => sm.Tag)
                .AsQueryable();

            if (userId.HasValue)
            {
                scanMappingsQuery = scanMappingsQuery.Where(sm => sm.UserId == userId);
            }

            var scanMappings = await scanMappingsQuery
                .Select(sm => new ScanMappingBackup
                {
                    CodeValue = sm.CodeValue,
                    CodeType = (int)sm.CodeType,
                    TagName = sm.Tag.TagName,
                    DisplayName = sm.DisplayName,
                    DefaultDescription = sm.DefaultDescription,
                    IsActive = sm.IsActive,
                    DateCreated = sm.DateCreated
                })
                .ToListAsync();

            // Export TodoLists with items and user filtering
            var todoListsQuery = _context.TodoLists
                .Include(l => l.Items)
                    .ThenInclude(i => i.CompletionTag)
                .AsQueryable();

            if (userId.HasValue)
            {
                todoListsQuery = todoListsQuery.Where(l => l.UserId == userId);
            }

            var todoLists = await todoListsQuery
                .Select(l => new TodoListBackup
                {
                    Name = l.Name,
                    DisplayOrder = l.DisplayOrder,
                    ShowOnHomepage = l.ShowOnHomepage,
                    DateCreated = l.DateCreated,
                    CompletionTagName = l.CompletionTag != null ? l.CompletionTag.TagName : null,
                    CompletionIsRecordType = l.CompletionTag != null && l.CompletionTag.IsRecordType,
                    AutoLogMode = l.AutoLogMode,
                    Items = l.Items.Select(i => new TodoItemBackup
                    {
                        Title = i.Title,
                        Notes = i.Notes,
                        StartDate = i.StartDate,
                        DueDate = i.DueDate,
                        NotifyAt = i.NotifyAt,
                        IsDone = i.IsDone,
                        DoneAt = i.DoneAt,
                        SkippedAt = i.SkippedAt,
                        DisplayOrder = i.DisplayOrder,
                        DateCreated = i.DateCreated,
                        RecurrenceType = i.RecurrenceType,
                        AutoLogMode = i.AutoLogMode,
                        CompletionTagName = i.CompletionTag != null ? i.CompletionTag.TagName : null
                    }).ToList()
                })
                .ToListAsync();

            // Reminders are flat (UserId-scoped) — no list container. A trigger's reminders are
            // passing nudges and are not backed up.
            var remindersQuery = _context.Reminders
                .Include(i => i.CompletionTag)
                .Where(i => i.TriggerId == null)
                .AsQueryable();

            if (userId.HasValue)
            {
                remindersQuery = remindersQuery.Where(i => i.UserId == userId);
            }

            var reminders = await remindersQuery
                .Select(i => new ReminderBackup
                {
                    Title = i.Title,
                    Notes = i.Notes,
                    NotifyAt = i.NotifyAt,
                    IsDone = i.IsDone,
                    DoneAt = i.DoneAt,
                    SkippedAt = i.SkippedAt,
                    DisplayOrder = i.DisplayOrder,
                    DateCreated = i.DateCreated,
                    RecurrenceType = i.RecurrenceType,
                    AutoLogMode = i.AutoLogMode,
                    CompletionTagName = i.CompletionTag != null ? i.CompletionTag.TagName : null,
                    CompletionIsRecordType = i.CompletionTag != null && i.CompletionTag.IsRecordType,
                    MonitorFromDate = i.MonitorFromDate,
                    MonitorToDate = i.MonitorToDate,
                    AllowUnfilled = i.AllowUnfilled,
                    Days = i.Days.Select(d => new ReminderDayBackup
                    {
                        Date = d.Date,
                        IsDone = d.IsDone,
                        DoneAt = d.DoneAt,
                        IsSkipped = d.IsSkipped,
                        SkippedAt = d.SkippedAt,
                        CompletionValue = d.CompletionValue
                    }).ToList(),
                    RecordDefaults = i.FieldDefaults
                        .OrderBy(d => d.FieldTag!.RecordFieldOrder)
                        .Select(d => new ReminderRecordDefaultBackup { Field = d.FieldTag!.TagName, Value = d.Value })
                        .ToList()
                })
                .ToListAsync();

            // A field travels by its name within its record type, as the record types' fields do.
            foreach (var reminder in reminders.Where(r => r.CompletionIsRecordType && r.CompletionTagName != null))
            {
                reminder.RecordDefaults.ForEach(d => d.Field = RecordFieldValues.FieldName(reminder.CompletionTagName!, d.Field));
            }

            var colorSchemes = await ExportColorSchemes(userId);
            var tagRules = await ExportTagRulesAsync(userId);
            var tagChecks = await ExportTagChecksAsync(userId);
            var tagTriggers = await ExportTagTriggersAsync(userId);
            var recordTypes = await ExportRecordTypesAsync(userId);

            var backupData = new BackupData
            {
                Metadata = new BackupMetadata
                {
                    ExportDate = DateTime.UtcNow,
                    Version = "2.0",
                    TotalInputTypes = inputTypes.Count,
                    TotalPatterns = patterns.Count,
                    TotalUnits = units.Count,
                    TotalTagOptionLists = tagOptionLists.Count,
                    TotalTagOptions = tagOptions.Count,
                    TotalTagGroups = tagGroups.Count,
                    TotalColorSchemes = colorSchemes.Count,
                    TotalTags = tags.Count,
                    TotalActivities = totalActivities,
                    TotalScanMappings = scanMappings.Count,
                    TotalTodoLists = todoLists.Count,
                    TotalTodoItems = todoLists.Sum(l => l.Items.Count),
                    TotalReminders = reminders.Count,
                    TotalTagRules = tagRules.Count,
                    TotalTagChecks = tagChecks.Count,
                    TotalTagTriggers = tagTriggers.Count,
                    TotalRecordTypes = recordTypes.Count,
                    TotalRecords = recordTypes.Sum(t => t.Records.Count)
                },
                InputTypes = inputTypes,
                Patterns = patterns,
                Units = units,
                TagOptionLists = tagOptionLists,
                TagOptions = tagOptions,
                TagGroups = tagGroups,
                ColorSchemes = colorSchemes,
                Tags = tags,
                Activities = activities,
                ScanMappings = scanMappings,
                TodoLists = todoLists,
                Reminders = reminders,
                TagRules = tagRules,
                TagChecks = tagChecks,
                TagTriggers = tagTriggers,
                RecordTypes = recordTypes
            };

            _logger.LogInformation("Data export completed successfully");

            return backupData;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during data export");
            throw;
        }
    }

    public async Task<BackupImportResult> ImportDataAsync(BackupData backupData, bool clearExistingData = false, Guid? userId = null)
    {
        _logger.LogInformation("Starting data import");

        var result = new BackupImportResult { Success = true };

        try
        {
            // Validate backup data first
            var validation = await ValidateBackupData(backupData);
            if (!validation.IsValid)
            {
                result.Success = false;
                result.Errors.AddRange(validation.Errors);
                result.Message = "Backup data validation failed";
                return result;
            }

            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                // Clear existing data if requested
                if (clearExistingData)
                {
                    result.Statistics.RecordsCleared = await ClearDataAsync(userId);
                }

                // Import in correct dependency order:
                // InputTypes -> Patterns -> Units -> TagOptionLists -> TagOptions -> TagGroups -> Tags -> Activities
                await ImportInputTypesAsync(backupData.InputTypes, result);
                await ImportPatternsAsync(backupData.Patterns, result);
                await ImportUnitsAsync(backupData.Units, result);
                await ImportTagOptionListsAsync(backupData.TagOptionLists, result, userId);
                await ImportTagOptionsAsync(backupData.TagOptions, result);
                await ImportTagGroupsAsync(backupData.TagGroups, result, userId);
                await ImportColorSchemes(backupData.ColorSchemes, result, userId);
                await ImportTagsAsync(backupData.Tags, result, userId);
                await ImportActivitiesAsync(backupData.Activities, result, userId);
                await ImportRecordTypesAsync(backupData.RecordTypes, result, userId);
                await ImportScanMappingsAsync(backupData.ScanMappings, result, userId);
                await ImportTodoListsAsync(backupData.TodoLists, result, userId);
                await ImportRemindersAsync(backupData.Reminders, result, userId);
                var importedRules = await ImportTagRulesAsync(backupData.TagRules, result, userId);
                await ImportTagChecksAsync(backupData.TagChecks, result, userId);
                await ImportTagTriggersAsync(backupData.TagTriggers, result, userId);

                await transaction.CommitAsync();

                // Rule values are recomputed from the restored sources as their own step, after
                // the import is safely committed.
                await RecomputeImportedRulesAsync(importedRules, result);
                result.Message = "Data import completed successfully";

                _logger.LogInformation("Data import completed successfully");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error during data import transaction");
                throw;
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = $"Import failed: {ex.Message}";
            result.Errors.Add(ex.Message);
            _logger.LogError(ex, "Data import failed");
        }

        return result;
    }

    public async Task<int> ClearDataAsync(Guid? userId = null)
    {
        _logger.LogInformation("Clearing data");

        int recordsCleared = 0;

        try
        {
            // Clear in reverse dependency order to avoid foreign key constraint violations
            
            // 1. Clear activities first (depends on tags)
            var activitiesQuery = _context.Activities.AsQueryable();
            if (userId.HasValue)
            {
                activitiesQuery = activitiesQuery.Where(a => a.UserId == userId);
            }
            var activitiesToDelete = await activitiesQuery.ToListAsync();
            _context.Activities.RemoveRange(activitiesToDelete);
            recordsCleared += activitiesToDelete.Count;

            // Records go with their values, before the tags (record types and their fields).
            var recordsToDelete = await _context.Records.Where(r => !userId.HasValue || r.UserId == userId).ToListAsync();
            _context.Records.RemoveRange(recordsToDelete);
            recordsCleared += recordsToDelete.Count;

            // 2. Clear scan mappings (depends on tags)
            var scanMappingsQuery = _context.ScanMappings.AsQueryable();
            if (userId.HasValue)
            {
                scanMappingsQuery = scanMappingsQuery.Where(sm => sm.UserId == userId);
            }
            var scanMappingsToDelete = await scanMappingsQuery.ToListAsync();
            _context.ScanMappings.RemoveRange(scanMappingsToDelete);
            recordsCleared += scanMappingsToDelete.Count;

            // 3. Clear todo items (depends on todo lists)
            var todoItemsQuery = _context.TodoItems
                .Include(i => i.List)
                .AsQueryable();
            if (userId.HasValue)
            {
                todoItemsQuery = todoItemsQuery.Where(i => i.List.UserId == userId);
            }
            var todoItemsToDelete = await todoItemsQuery.ToListAsync();
            _context.TodoItems.RemoveRange(todoItemsToDelete);
            recordsCleared += todoItemsToDelete.Count;

            // 4. Clear todo lists
            var todoListsQuery = _context.TodoLists.AsQueryable();
            if (userId.HasValue)
            {
                todoListsQuery = todoListsQuery.Where(l => l.UserId == userId);
            }
            var todoListsToDelete = await todoListsQuery.ToListAsync();
            _context.TodoLists.RemoveRange(todoListsToDelete);
            recordsCleared += todoListsToDelete.Count;

            // Tag Activity Relations rules, checks and triggers reference tags (Restrict), so they
            // go before the tags.
            recordsCleared += await RemoveTagTriggersAsync(userId);

            var tagChecksQuery = _context.TagChecks.AsQueryable();
            if (userId.HasValue)
            {
                tagChecksQuery = tagChecksQuery.Where(c => c.UserId == userId);
            }
            var tagChecksToDelete = await tagChecksQuery.ToListAsync();
            _context.TagChecks.RemoveRange(tagChecksToDelete);
            recordsCleared += tagChecksToDelete.Count;

            var tagRulesQuery = _context.TagRules.Include(r => r.Sources).AsQueryable();
            if (userId.HasValue)
            {
                tagRulesQuery = tagRulesQuery.Where(r => r.UserId == userId);
            }
            var tagRulesToDelete = await tagRulesQuery.ToListAsync();
            _context.TagRules.RemoveRange(tagRulesToDelete);
            recordsCleared += tagRulesToDelete.Count;

            // 5. Clear tags (depends on units and option lists)
            var tagsQuery = _context.Tags.AsQueryable();
            if (userId.HasValue)
            {
                tagsQuery = tagsQuery.Where(t => t.UserId == userId);
            }
            var tagsToDelete = await tagsQuery.ToListAsync();
            _context.Tags.RemoveRange(tagsToDelete);
            recordsCleared += tagsToDelete.Count;

            // 7. Clear tag groups
            var tagGroupsQuery = _context.TagGroups.AsQueryable();
            if (userId.HasValue)
            {
                tagGroupsQuery = tagGroupsQuery.Where(g => g.UserId == userId);
            }
            var tagGroupsToDelete = await tagGroupsQuery.ToListAsync();
            _context.TagGroups.RemoveRange(tagGroupsToDelete);
            recordsCleared += tagGroupsToDelete.Count;

            // 8. Clear tag options (depends on tag option lists)
            var tagOptionsQuery = _context.TagOptions
                .Include(to => to.OptionList)
                .AsQueryable();
            if (userId.HasValue)
            {
                tagOptionsQuery = tagOptionsQuery.Where(to => to.OptionList != null && to.OptionList.UserId == userId);
            }
            var tagOptionsToDelete = await tagOptionsQuery.ToListAsync();
            _context.TagOptions.RemoveRange(tagOptionsToDelete);
            recordsCleared += tagOptionsToDelete.Count;

            // 9. Clear tag option lists
            var tagOptionListsQuery = _context.TagOptionLists.AsQueryable();
            if (userId.HasValue)
            {
                tagOptionListsQuery = tagOptionListsQuery.Where(ol => ol.UserId == userId);
            }
            var tagOptionListsToDelete = await tagOptionListsQuery.ToListAsync();
            _context.TagOptionLists.RemoveRange(tagOptionListsToDelete);
            recordsCleared += tagOptionListsToDelete.Count;

            // What is left of the reminders: a trigger's done ones were kept above, and the
            // standalone ones. Their days go with them.
            var remindersToDelete = await _context.Reminders
                .Include(r => r.Days)
                .Where(r => !userId.HasValue || r.UserId == userId)
                .ToListAsync();
            _context.Reminders.RemoveRange(remindersToDelete);
            recordsCleared += remindersToDelete.Count;

            var dayLocksToDelete = await _context.TagDayLocks.Where(l => !userId.HasValue || l.UserId == userId).ToListAsync();
            _context.TagDayLocks.RemoveRange(dayLocksToDelete);
            recordsCleared += dayLocksToDelete.Count;

            var colorSchemesToDelete = await _context.ColorSchemes
                .Include(c => c.Entries)
                .Where(c => !userId.HasValue || c.UserId == userId)
                .ToListAsync();
            _context.ColorSchemes.RemoveRange(colorSchemesToDelete);
            recordsCleared += colorSchemesToDelete.Count;

            var eventLogsToDelete = await _context.EventLogs
                .Include(e => e.Detail)
                .Where(e => !userId.HasValue || e.UserId == userId)
                .ToListAsync();
            _context.EventLogs.RemoveRange(eventLogsToDelete);
            recordsCleared += eventLogsToDelete.Count;

            // Input types, patterns, quantities and units stay: a database can't work without
            // them, and nothing puts them back.

            await _context.SaveChangesAsync();

            _logger.LogInformation("Data cleared successfully");
            return recordsCleared;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during data clearing");
            throw;
        }
    }

    public Task<BackupValidationResult> ValidateBackupData(BackupData backupData)
    {
        var result = new BackupValidationResult { IsValid = true };

        if (backupData == null)
        {
            result.IsValid = false;
            result.Errors.Add("Backup data is null");
            return Task.FromResult(result);
        }

        // Validate metadata
        if (backupData.Metadata == null)
        {
            result.Warnings.Add("Metadata is missing");
        }

        // Validate tags have unique names
        var duplicateTagNames = backupData.Tags
            .GroupBy(t => t.TagName)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicateTagNames.Any())
        {
            result.Errors.Add($"Duplicate tag names found: {string.Join(", ", duplicateTagNames)}");
            result.IsValid = false;
        }

        // Validate activities reference existing tags
        var tagNames = backupData.Tags.Select(t => t.TagName).ToHashSet();
        var invalidActivities = backupData.Activities
            .Where(a => !tagNames.Contains(a.TagName))
            .ToList();

        if (invalidActivities.Any())
        {
            result.Errors.Add($"Found {invalidActivities.Count} activities referencing non-existent tags");
            result.IsValid = false;
        }

        // Validate streak dates
        var invalidStreaks = backupData.Activities
            .Where(a => a.StreakEndDate.HasValue && a.StreakEndDate.Value.Date < a.DateStarted.Date)
            .ToList();

        if (invalidStreaks.Any())
        {
            result.Errors.Add($"Found {invalidStreaks.Count} activities with StreakEndDate before DateStarted");
            result.IsValid = false;
        }

        // Validate InputType references
        var inputTypeNames = backupData.InputTypes.Select(it => it.Name).ToHashSet();
        var invalidTagInputTypes = backupData.Tags
            .Where(t => !string.IsNullOrEmpty(t.InputTypeName) && !inputTypeNames.Contains(t.InputTypeName))
            .ToList();

        if (invalidTagInputTypes.Any())
        {
            result.Errors.Add($"Found {invalidTagInputTypes.Count} tags referencing non-existent input types");
            result.IsValid = false;
        }

        // Validate Pattern references
        var patternNames = backupData.Patterns.Select(p => p.Name).ToHashSet();
        var invalidTagPatterns = backupData.Tags
            .Where(t => !string.IsNullOrEmpty(t.PatternName) && !patternNames.Contains(t.PatternName))
            .ToList();

        if (invalidTagPatterns.Any())
        {
            result.Errors.Add($"Found {invalidTagPatterns.Count} tags referencing non-existent patterns");
            result.IsValid = false;
        }

        // Validate Unit references in tags
        var unitKeys = backupData.Units.Select(u => u.Key).ToHashSet();
        var invalidTagUnits = backupData.Tags
            .Where(t => !string.IsNullOrEmpty(t.UnitKey) && !unitKeys.Contains(t.UnitKey))
            .ToList();

        if (invalidTagUnits.Any())
        {
            result.Warnings.Add($"Found {invalidTagUnits.Count} tags referencing non-existent units (will be skipped)");
        }

        // Validate TagOptionList references in tags
        var tagOptionListNames = backupData.TagOptionLists.Select(ol => ol.Name).ToHashSet();
        var invalidTagOptionLists = backupData.Tags
            .Where(t => !string.IsNullOrEmpty(t.OptionListKey) && !tagOptionListNames.Contains(t.OptionListKey))
            .ToList();

        if (invalidTagOptionLists.Any())
        {
            result.Warnings.Add($"Found {invalidTagOptionLists.Count} tags referencing non-existent option lists (will be skipped)");
        }

        // Validate TagOptions reference existing TagOptionLists
        var invalidTagOptions = backupData.TagOptions
            .Where(to => !tagOptionListNames.Contains(to.TagOptionListKey))
            .ToList();

        if (invalidTagOptions.Any())
        {
            result.Warnings.Add($"Found {invalidTagOptions.Count} tag options referencing non-existent option lists (will be skipped)");
        }

        // Validate ScanMapping references
        var invalidScanMappings = backupData.ScanMappings
            .Where(sm => !string.IsNullOrEmpty(sm.TagName) && !tagNames.Contains(sm.TagName))
            .ToList();

        if (invalidScanMappings.Any())
        {
            result.Errors.Add($"Found {invalidScanMappings.Count} scan mappings referencing non-existent tags");
            result.IsValid = false;
        }

        // Validate ScanMapping duplicate CodeValues
        var duplicateCodeValues = backupData.ScanMappings
            .GroupBy(sm => sm.CodeValue)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicateCodeValues.Any())
        {
            result.Errors.Add($"Duplicate scan mapping code values found: {string.Join(", ", duplicateCodeValues)}");
            result.IsValid = false;
        }

        return Task.FromResult(result);
    }

    private async Task ImportInputTypesAsync(List<InputTypeBackup> inputTypes, BackupImportResult result)
    {
        var existingInputTypes = await _context.InputTypes
            .Select(it => it.Name)
            .ToHashSetAsync();

        foreach (var inputType in inputTypes)
        {
            if (existingInputTypes.Contains(inputType.Name))
            {
                result.Statistics.InputTypesSkipped++;
                continue;
            }

            var entity = new InputType
            {
                Name = inputType.Name
            };

            _context.InputTypes.Add(entity);
            result.Statistics.InputTypesImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportPatternsAsync(List<PatternBackup> patterns, BackupImportResult result)
    {
        var existingPatterns = await _context.Patterns
            .Select(p => p.Name)
            .ToHashSetAsync();

        foreach (var pattern in patterns)
        {
            if (existingPatterns.Contains(pattern.Name))
            {
                result.Statistics.PatternsSkipped++;
                continue;
            }

            var entity = new Pattern
            {
                Name = pattern.Name,
                PatternValue = pattern.PatternValue,
                Description = pattern.Description
            };

            _context.Patterns.Add(entity);
            result.Statistics.PatternsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportUnitsAsync(List<UnitBackup> units, BackupImportResult result)
    {
        var existingUnits = await _context.Units
            .Select(u => u.Key)
            .ToHashSetAsync();

        // Get quantity lookup for foreign key resolution
        var quantityLookup = await _context.Set<Quantity>()
            .ToDictionaryAsync(q => q.Key, q => q.Id);

        foreach (var unit in units)
        {
            if (existingUnits.Contains(unit.Key))
            {
                result.Statistics.UnitsSkipped++;
                continue;
            }

            var entity = new Unit
            {
                Key = unit.Key,
                Symbol = unit.Symbol,
                AToBase = unit.AToBase,
                BToBase = unit.BToBase,
                Decimals = unit.Decimals,
                QuantityId = !string.IsNullOrEmpty(unit.QuantityKey) && quantityLookup.ContainsKey(unit.QuantityKey)
                    ? quantityLookup[unit.QuantityKey]
                    : 0
            };

            _context.Units.Add(entity);
            result.Statistics.UnitsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportTagOptionListsAsync(List<TagOptionListBackup> tagOptionLists, BackupImportResult result, Guid? userId)
    {
        var existingTagOptionLists = await _context.TagOptionLists
            .Where(ol => userId == null || ol.UserId == userId)
            .Select(ol => ol.Name)
            .ToHashSetAsync();

        foreach (var list in tagOptionLists)
        {
            if (existingTagOptionLists.Contains(list.Name))
            {
                result.Statistics.TagOptionListsSkipped++;
                continue;
            }

            var entity = new TagOptionList
            {
                Name = list.Name,
                UserId = userId
            };

            _context.TagOptionLists.Add(entity);
            result.Statistics.TagOptionListsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportTagOptionsAsync(List<TagOptionBackup> tagOptions, BackupImportResult result)
    {
        // Get tag option list lookup
        var tagOptionListLookup = await _context.TagOptionLists
            .ToDictionaryAsync(ol => ol.Name, ol => ol.Id);

        foreach (var option in tagOptions)
        {
            if (string.IsNullOrEmpty(option.TagOptionListKey) || !tagOptionListLookup.ContainsKey(option.TagOptionListKey))
            {
                result.Warnings.Add($"Skipping tag option '{option.Value}' - unknown list '{option.TagOptionListKey}'");
                result.Statistics.TagOptionsSkipped++;
                continue;
            }

            var entity = new TagOption
            {
                Value = option.Value,
                DisplayName = option.DisplayName,
                OptionListId = tagOptionListLookup[option.TagOptionListKey]
            };

            _context.TagOptions.Add(entity);
            result.Statistics.TagOptionsImported++;
        }

        await _context.SaveChangesAsync();
    }

    // Colour schemes travel whole, with their entries. Tags and record fields name their scheme.
    private async Task<List<ColorSchemeBackup>> ExportColorSchemes(Guid? userId)
    {
        return await _context.ColorSchemes
            .Where(c => userId == null || c.UserId == userId)
            .OrderBy(c => c.Name)
            .Select(c => new ColorSchemeBackup
            {
                Name = c.Name,
                Description = c.Description,
                DisplayOrder = c.DisplayOrder,
                DateCreated = c.DateCreated,
                Entries = c.Entries
                    .OrderBy(e => e.SortOrder)
                    .ThenBy(e => e.Id)
                    .Select(e => new ColorSchemeEntryBackup
                    {
                        RangeFrom = e.RangeFrom,
                        RangeTo = e.RangeTo,
                        Color = e.Color,
                        SortOrder = e.SortOrder,
                        Label = e.Label
                    })
                    .ToList()
            })
            .ToListAsync();
    }

    // A scheme whose name the user already has is left as it is, like a tag group.
    private async Task ImportColorSchemes(List<ColorSchemeBackup> colorSchemes, BackupImportResult result, Guid? userId)
    {
        if (colorSchemes.Count == 0)
        {
            return;
        }

        var existingNames = await _context.ColorSchemes
            .Where(c => userId == null || c.UserId == userId)
            .Select(c => c.Name)
            .ToHashSetAsync();

        foreach (var scheme in colorSchemes)
        {
            if (string.IsNullOrWhiteSpace(scheme.Name) || !existingNames.Add(scheme.Name))
            {
                result.Statistics.ColorSchemesSkipped++;
                continue;
            }

            _context.ColorSchemes.Add(new ColorScheme
            {
                Name = scheme.Name,
                UserId = userId ?? Guid.Empty,
                Description = scheme.Description,
                DisplayOrder = scheme.DisplayOrder,
                DateCreated = scheme.DateCreated == default ? DateTime.UtcNow : scheme.DateCreated,
                Entries = scheme.Entries
                    .Select(e => new ColorSchemeEntry
                    {
                        RangeFrom = e.RangeFrom,
                        RangeTo = e.RangeTo,
                        Color = e.Color,
                        SortOrder = e.SortOrder,
                        Label = e.Label
                    })
                    .ToList()
            });
            result.Statistics.ColorSchemesImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task<Dictionary<string, int>> ColorSchemeIdsByName(Guid? userId)
    {
        return (await _context.ColorSchemes.Where(c => userId == null || c.UserId == userId).ToListAsync())
            .GroupBy(c => c.Name)
            .ToDictionary(g => g.Key, g => g.First().Id);
    }

    private async Task ImportTagGroupsAsync(List<TagGroupBackup> tagGroups, BackupImportResult result, Guid? userId)
    {
        var existingGroupNames = await _context.TagGroups
            .Where(g => userId == null || g.UserId == userId)
            .Select(g => g.Name)
            .ToHashSetAsync();

        foreach (var group in tagGroups)
        {
            if (existingGroupNames.Contains(group.Name))
            {
                result.Statistics.TagGroupsSkipped++;
                continue;
            }

            var entity = new TagGroup
            {
                Name = group.Name,
                UserId = userId ?? Guid.Empty,
                Description = group.Description,
                DisplayOrder = group.DisplayOrder,
                DateCreated = group.DateCreated
            };

            _context.TagGroups.Add(entity);
            result.Statistics.TagGroupsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportTagsAsync(List<TagBackup> tags, BackupImportResult result, Guid? userId)
    {
        // Get lookup dictionaries for references
        var inputTypeLookup = await _context.InputTypes
            .ToDictionaryAsync(it => it.Name, it => it.Id);
        
        var patternLookup = await _context.Patterns
            .ToDictionaryAsync(p => p.Name, p => p.Id);

        var unitLookup = await _context.Units
            .ToDictionaryAsync(u => u.Key, u => u.Id);

        var tagOptionListLookup = await _context.TagOptionLists
            .Where(ol => userId == null || ol.UserId == userId)
            .ToDictionaryAsync(ol => ol.Name, ol => ol.Id);

        var tagGroupLookup = await _context.TagGroups
            .Where(g => userId == null || g.UserId == userId)
            .ToDictionaryAsync(g => g.Name, g => g.Id);

        var colorSchemeLookup = await ColorSchemeIdsByName(userId);

        var existingTagNames = await _context.Tags
            .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
            .Select(t => t.TagName)
            .ToHashSetAsync();

        foreach (var tag in tags)
        {
            if (existingTagNames.Contains(tag.TagName))
            {
                result.Statistics.TagsSkipped++;
                continue;
            }

            var entity = new Tag
            {
                TagName = tag.TagName,
                Description = tag.Description,
                InputTypeId = !string.IsNullOrEmpty(tag.InputTypeName) && inputTypeLookup.ContainsKey(tag.InputTypeName) 
                    ? inputTypeLookup[tag.InputTypeName] : null,
                IsRequired = tag.IsRequired,
                TimeGranularity = tag.TimeGranularity,
                IsRepeatable = tag.IsRepeatable,
                IsRange = tag.IsRange,
                PatternId = !string.IsNullOrEmpty(tag.PatternName) && patternLookup.ContainsKey(tag.PatternName)
                    ? patternLookup[tag.PatternName] : null,
                UnitId = !string.IsNullOrEmpty(tag.UnitKey) && unitLookup.ContainsKey(tag.UnitKey)
                    ? unitLookup[tag.UnitKey] : null,
                MinValue = tag.MinValue,
                MaxValue = tag.MaxValue,
                Step = tag.Step,
                DefaultValue = tag.DefaultValue,
                OptionListId = !string.IsNullOrEmpty(tag.OptionListKey) && tagOptionListLookup.ContainsKey(tag.OptionListKey)
                    ? tagOptionListLookup[tag.OptionListKey] : null,
                GroupId = !string.IsNullOrEmpty(tag.GroupName) && tagGroupLookup.ContainsKey(tag.GroupName)
                    ? tagGroupLookup[tag.GroupName] : null,
                ColorSchemeId = !string.IsNullOrEmpty(tag.ColorSchemeName) && colorSchemeLookup.TryGetValue(tag.ColorSchemeName, out var colorSchemeId)
                    ? colorSchemeId : null,
                UserId = userId ?? Guid.Empty
            };

            _context.Tags.Add(entity);
            result.Statistics.TagsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportActivitiesAsync(List<ActivityBackup> activities, BackupImportResult result, Guid? userId)
    {
        // Get tag lookup
        var tagLookup = await _context.Tags
            .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
            .ToDictionaryAsync(t => t.TagName, t => t.Id);

        foreach (var activity in activities)
        {
            if (!tagLookup.ContainsKey(activity.TagName))
            {
                result.Warnings.Add($"Skipping activity with unknown tag: {activity.TagName}");
                result.Statistics.ActivitiesSkipped++;
                continue;
            }

            var tagId = tagLookup[activity.TagName];
            var resolvedUserId = userId ?? Guid.Empty;

            if (activity.StreakEndDate.HasValue)
            {
                var startDate = activity.DateStarted.Date;
                var endDate = activity.StreakEndDate.Value.Date;

                for (var date = startDate; date <= endDate; date = date.AddDays(1))
                {
                    var entity = new Activity
                    {
                        DateCreated = activity.DateCreated,
                        DateStarted = date.Add(activity.DateStarted.TimeOfDay),
                        DateFinished = activity.DateFinished,
                        Description = activity.Description,
                        TagId = tagId,
                        UserId = resolvedUserId
                    };

                    _context.Activities.Add(entity);
                    result.Statistics.ActivitiesImported++;
                }
            }
            else
            {
                var entity = new Activity
                {
                    DateCreated = activity.DateCreated,
                    DateStarted = activity.DateStarted,
                    DateFinished = activity.DateFinished,
                    Description = activity.Description,
                    TagId = tagId,
                    UserId = resolvedUserId
                };

                _context.Activities.Add(entity);
                result.Statistics.ActivitiesImported++;
            }
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportScanMappingsAsync(List<ScanMappingBackup> scanMappings, BackupImportResult result, Guid? userId)
    {
        var tagLookup = await _context.Tags
            .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
            .ToDictionaryAsync(t => t.TagName, t => t.Id);

        var existingCodeValues = await _context.ScanMappings
            .Where(sm => userId == null || sm.UserId == userId)
            .Select(sm => sm.CodeValue)
            .ToHashSetAsync();

        foreach (var mapping in scanMappings)
        {
            if (existingCodeValues.Contains(mapping.CodeValue))
            {
                result.Statistics.ScanMappingsSkipped++;
                continue;
            }

            if (string.IsNullOrEmpty(mapping.TagName) || !tagLookup.ContainsKey(mapping.TagName))
            {
                result.Warnings.Add($"Skipping scan mapping '{mapping.CodeValue}' - unknown tag '{mapping.TagName}'");
                result.Statistics.ScanMappingsSkipped++;
                continue;
            }

            var entity = new ScanMapping
            {
                CodeValue = mapping.CodeValue,
                CodeType = (Domain.Enums.CodeType)mapping.CodeType,
                TagId = tagLookup[mapping.TagName],
                UserId = userId ?? Guid.Empty,
                DisplayName = mapping.DisplayName,
                DefaultDescription = mapping.DefaultDescription,
                IsActive = mapping.IsActive,
                DateCreated = mapping.DateCreated
            };

            _context.ScanMappings.Add(entity);
            result.Statistics.ScanMappingsImported++;
        }

        await _context.SaveChangesAsync();
    }

    private async Task ImportTodoListsAsync(List<TodoListBackup> todoLists, BackupImportResult result, Guid? userId)
    {
        var tagLookup = await _context.Tags
            .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
            .ToDictionaryAsync(t => t.TagName, t => t.Id);

        // A record type may share its name with a tag, so the backup says which one it means.
        // Record types are restored before todo lists.
        var recordTypeLookup = (await _context.Tags
                .Where(t => (userId == null || t.UserId == userId) && t.IsRecordType)
                .ToListAsync())
            .GroupBy(t => t.TagName)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var existingListNames = await _context.TodoLists
            .Where(l => userId == null || l.UserId == userId)
            .Select(l => l.Name)
            .ToHashSetAsync();

        foreach (var list in todoLists)
        {
            if (existingListNames.Contains(list.Name))
            {
                result.Statistics.TodoListsSkipped++;
                result.Statistics.TodoItemsSkipped += list.Items.Count;
                continue;
            }

            int? listTagId = null;
            var listLookup = list.CompletionIsRecordType ? recordTypeLookup : tagLookup;
            if (!string.IsNullOrEmpty(list.CompletionTagName) && listLookup.TryGetValue(list.CompletionTagName, out var foundListTagId))
            {
                listTagId = foundListTagId;
            }

            var listEntity = new TodoList
            {
                Name = list.Name,
                DisplayOrder = list.DisplayOrder,
                ShowOnHomepage = list.ShowOnHomepage,
                DateCreated = list.DateCreated,
                CompletionTagId = listTagId,
                AutoLogMode = list.AutoLogMode,
                UserId = userId ?? Guid.Empty
            };

            _context.TodoLists.Add(listEntity);
            await _context.SaveChangesAsync();
            result.Statistics.TodoListsImported++;

            foreach (var item in list.Items)
            {
                int? completionTagId = null;
                if (!string.IsNullOrEmpty(item.CompletionTagName) && tagLookup.ContainsKey(item.CompletionTagName))
                {
                    completionTagId = tagLookup[item.CompletionTagName];
                }

                var itemEntity = new TodoItem
                {
                    ListId = listEntity.Id,
                    Title = item.Title,
                    Notes = item.Notes,
                    StartDate = item.StartDate,
                    DueDate = item.DueDate,
                    NotifyAt = item.NotifyAt,
                    IsDone = item.IsDone,
                    DoneAt = item.DoneAt,
                    SkippedAt = item.SkippedAt,
                    DisplayOrder = item.DisplayOrder,
                    DateCreated = item.DateCreated,
                    RecurrenceType = item.RecurrenceType,
                    AutoLogMode = item.AutoLogMode,
                    CompletionTagId = completionTagId
                };

                _context.TodoItems.Add(itemEntity);
                result.Statistics.TodoItemsImported++;
            }

            await _context.SaveChangesAsync();
        }
    }

    private async Task ImportRemindersAsync(List<ReminderBackup> reminders, BackupImportResult result, Guid? userId)
    {
        var tagLookup = await _context.Tags
            .Where(t => (userId == null || t.UserId == userId) && !t.IsRecordType)
            .ToDictionaryAsync(t => t.TagName, t => t.Id);

        // A record type may share its name with a tag, so the backup says which one it means.
        // Record types are restored before reminders.
        var recordTypeLookup = (await _context.Tags
                .Where(t => (userId == null || t.UserId == userId) && t.IsRecordType)
                .ToListAsync())
            .GroupBy(t => t.TagName)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var existingTitles = await _context.Reminders
            .Where(r => userId == null || r.UserId == userId)
            .Select(r => r.Title)
            .ToHashSetAsync();

        foreach (var item in reminders)
        {
            if (existingTitles.Contains(item.Title))
            {
                result.Statistics.RemindersSkipped++;
                continue;
            }

            int? completionTagId = null;
            var completionLookup = item.CompletionIsRecordType ? recordTypeLookup : tagLookup;
            if (!string.IsNullOrEmpty(item.CompletionTagName) && completionLookup.TryGetValue(item.CompletionTagName, out var lookedUpId))
            {
                completionTagId = lookedUpId;
            }

            // Pre-filled values name their fields within the record type restored before.
            var fieldDefaults = new List<ReminderFieldDefault>();
            if (item.CompletionIsRecordType && completionTagId is int recordTypeId && item.RecordDefaults.Count > 0)
            {
                var fields = await _context.Tags
                    .Where(t => t.RecordTypeId == recordTypeId)
                    .ToDictionaryAsync(t => t.TagName, t => t.Id);
                foreach (var value in item.RecordDefaults)
                {
                    if (fields.TryGetValue(RecordFieldValues.TagName(item.CompletionTagName!, value.Field), out var fieldId))
                    {
                        fieldDefaults.Add(new ReminderFieldDefault { UserId = userId ?? Guid.Empty, FieldTagId = fieldId, Value = value.Value });
                    }
                    else
                    {
                        result.Warnings.Add($"Reminder '{item.Title}': the pre-filled field '{value.Field}' is not in record type '{item.CompletionTagName}'; it was left out.");
                    }
                }
            }

            var itemEntity = new Reminder
            {
                UserId = userId ?? Guid.Empty,
                Title = item.Title,
                Notes = item.Notes,
                NotifyAt = item.NotifyAt,
                IsDone = item.IsDone,
                DoneAt = item.DoneAt,
                SkippedAt = item.SkippedAt,
                DisplayOrder = item.DisplayOrder,
                DateCreated = item.DateCreated,
                RecurrenceType = item.RecurrenceType,
                AutoLogMode = item.AutoLogMode,
                CompletionTagId = completionTagId,
                MonitorFromDate = item.MonitorFromDate,
                MonitorToDate = item.MonitorToDate,
                AllowUnfilled = item.AllowUnfilled,
                Days = item.Days.Select(d => new ReminderDay
                {
                    UserId = userId ?? Guid.Empty,
                    Date = d.Date,
                    IsDone = d.IsDone,
                    DoneAt = d.DoneAt,
                    IsSkipped = d.IsSkipped,
                    SkippedAt = d.SkippedAt,
                    CompletionValue = d.CompletionValue
                }).ToList(),
                FieldDefaults = fieldDefaults
            };

            _context.Reminders.Add(itemEntity);
            result.Statistics.RemindersImported++;
        }

        await _context.SaveChangesAsync();
    }

    // NEW: Secure user-scoped backup methods (v2.0)
    
    /// <summary>
    /// Creates a secure backup of the current user's data (activities and tags only, no user credentials)
    /// </summary>
    public async Task<SecureBackupDto> CreateSecureBackup(Guid userId)
    {
        _logger.LogInformation("Creating secure backup");

        try
        {
            // Export user's tags (excluding sensitive data, user IDs)
            var userTags = await _context.Tags
                .Include(t => t.InputType)
                .Include(t => t.Pattern)
                .Where(t => t.UserId == userId && t.RecordTypeId == null && !t.IsRecordType)
                .Select(t => new SecureTagBackupDto
                {
                    Id = t.Id,
                    TagName = t.TagName,
                    InputTypeName = t.InputType != null ? t.InputType.Name : null,
                    IsRequired = t.IsRequired,
                    TimeGranularity = t.TimeGranularity.ToString(),
                    IsRepeatable = t.IsRepeatable,
                    IsRange = t.IsRange,
                    PatternName = t.Pattern != null ? t.Pattern.Name : null,
                    ColorSchemeName = t.ColorScheme != null ? t.ColorScheme.Name : null
                    // Note: UserId explicitly excluded for security
                })
                .ToListAsync();

            // Export user's activities (excluding sensitive data, user IDs)
            var userActivities = await _context.Activities
                .Include(a => a.Tag)
                .Where(a => a.UserId == userId)
                .Where(a => a.RuleId == null && a.RecordId == null && a.Tag.RecordTypeId == null)
                .Select(a => new SecureActivityBackupDto
                {
                    Id = a.Id,
                    Description = a.Description,
                    DateCreated = a.DateCreated,
                    DateStarted = a.DateStarted,
                    DateFinished = a.DateFinished,
                    TagName = a.Tag.TagName // For restoration matching
                    // Note: UserId explicitly excluded for security
                })
                .ToListAsync();

            // Export user's tag groups
            var userTagGroups = await _context.TagGroups
                .Where(g => g.UserId == userId)
                .Select(g => new SecureTagGroupBackupDto
                {
                    Name = g.Name,
                    Description = g.Description,
                    DisplayOrder = g.DisplayOrder,
                    DateCreated = g.DateCreated
                })
                .ToListAsync();

            // Export user's tag option lists
            var userTagOptionLists = await _context.TagOptionLists
                .Where(ol => ol.UserId == userId)
                .Select(ol => new SecureTagOptionListBackupDto
                {
                    Name = ol.Name
                })
                .ToListAsync();

            // Export user's tag options (via user's option lists)
            var userTagOptions = await _context.TagOptions
                .Include(to => to.OptionList)
                .Where(to => to.OptionList != null && to.OptionList.UserId == userId)
                .Select(to => new SecureTagOptionBackupDto
                {
                    Value = to.Value,
                    DisplayName = to.DisplayName,
                    TagOptionListKey = to.OptionList != null ? to.OptionList.Name : string.Empty
                })
                .ToListAsync();

            // Export user's scan mappings
            var userScanMappings = await _context.ScanMappings
                .Include(sm => sm.Tag)
                .Where(sm => sm.UserId == userId)
                .Select(sm => new SecureScanMappingBackupDto
                {
                    CodeValue = sm.CodeValue,
                    CodeType = (int)sm.CodeType,
                    TagName = sm.Tag.TagName,
                    DisplayName = sm.DisplayName,
                    DefaultDescription = sm.DefaultDescription,
                    IsActive = sm.IsActive,
                    DateCreated = sm.DateCreated
                })
                .ToListAsync();

            var secureBackup = new SecureBackupDto
            {
                CreatedAt = DateTime.UtcNow,
                Version = "2.1",
                Activities = userActivities,
                Tags = userTags,
                TagGroups = userTagGroups,
                ColorSchemes = await ExportColorSchemes(userId),
                TagOptionLists = userTagOptionLists,
                TagOptions = userTagOptions,
                ScanMappings = userScanMappings,
                TagRules = await ExportTagRulesAsync(userId),
                TagChecks = await ExportTagChecksAsync(userId),
                TagTriggers = await ExportTagTriggersAsync(userId),
                RecordTypes = await ExportRecordTypesAsync(userId)
            };

            _logger.LogInformation("Secure backup created successfully");

            return secureBackup;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during secure backup creation");
            throw;
        }
    }

    /// <summary>
    /// Restores data from secure backup and assigns it to the specified user
    /// </summary>
    public async Task<BackupImportResult> RestoreSecureBackup(SecureBackupDto backup, Guid userId)
    {
        _logger.LogInformation("Starting secure backup restore");
        
        var result = new BackupImportResult { Success = true };
        
        try
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            
            try
            {
                // Step 1: Import tag option lists
                foreach (var listDto in backup.TagOptionLists)
                {
                    var exists = await _context.TagOptionLists
                        .AnyAsync(ol => ol.Name == listDto.Name && ol.UserId == userId);

                    if (!exists)
                    {
                        _context.TagOptionLists.Add(new TagOptionList
                        {
                            Name = listDto.Name,
                            UserId = userId
                        });
                        result.Statistics.TagOptionListsImported++;
                    }
                    else
                    {
                        result.Statistics.TagOptionListsSkipped++;
                    }
                }

                await _context.SaveChangesAsync();

                // Step 2: Import tag options
                var optionListLookup = await _context.TagOptionLists
                    .Where(ol => ol.UserId == userId)
                    .ToDictionaryAsync(ol => ol.Name, ol => ol.Id);

                foreach (var optionDto in backup.TagOptions)
                {
                    if (!optionListLookup.TryGetValue(optionDto.TagOptionListKey, out var listId))
                    {
                        result.Statistics.TagOptionsSkipped++;
                        continue;
                    }

                    _context.TagOptions.Add(new TagOption
                    {
                        Value = optionDto.Value,
                        DisplayName = optionDto.DisplayName,
                        OptionListId = listId
                    });
                    result.Statistics.TagOptionsImported++;
                }

                await _context.SaveChangesAsync();

                // Step 3: Import tag groups
                foreach (var groupDto in backup.TagGroups)
                {
                    var exists = await _context.TagGroups
                        .AnyAsync(g => g.Name == groupDto.Name && g.UserId == userId);

                    if (!exists)
                    {
                        _context.TagGroups.Add(new TagGroup
                        {
                            Name = groupDto.Name,
                            UserId = userId,
                            Description = groupDto.Description,
                            DisplayOrder = groupDto.DisplayOrder,
                            DateCreated = groupDto.DateCreated
                        });
                        result.Statistics.TagGroupsImported++;
                    }
                    else
                    {
                        result.Statistics.TagGroupsSkipped++;
                    }
                }

                await _context.SaveChangesAsync();

                await ImportColorSchemes(backup.ColorSchemes, result, userId);
                var colorSchemeLookup = await ColorSchemeIdsByName(userId);

                // Step 4: Import tags with current user ID
                var tagGroupLookup = await _context.TagGroups
                    .Where(g => g.UserId == userId)
                    .ToDictionaryAsync(g => g.Name, g => g.Id);

                foreach (var tagDto in backup.Tags)
                {
                    var existingTag = await _context.Tags
                        .FirstOrDefaultAsync(t => t.TagName == tagDto.TagName && t.UserId == userId && !t.IsRecordType);
                    
                    if (existingTag == null)
                    {
                        int? inputTypeId = null;
                        if (!string.IsNullOrEmpty(tagDto.InputTypeName))
                        {
                            var inputType = await _context.InputTypes
                                .FirstOrDefaultAsync(it => it.Name == tagDto.InputTypeName);
                            inputTypeId = inputType?.Id;
                        }

                        int? patternId = null;
                        if (!string.IsNullOrEmpty(tagDto.PatternName))
                        {
                            var pattern = await _context.Patterns
                                .FirstOrDefaultAsync(p => p.Name == tagDto.PatternName);
                            patternId = pattern?.Id;
                        }

                        var timeGranularity = Domain.Enums.TimeGranularity.Exact;
                        if (!string.IsNullOrEmpty(tagDto.TimeGranularity))
                        {
                            Enum.TryParse<Domain.Enums.TimeGranularity>(tagDto.TimeGranularity, out timeGranularity);
                        }

                        var newTag = new Tag
                        {
                            TagName = tagDto.TagName,
                            InputTypeId = inputTypeId,
                            IsRequired = tagDto.IsRequired,
                            TimeGranularity = timeGranularity,
                            IsRepeatable = tagDto.IsRepeatable,
                            IsRange = tagDto.IsRange,
                            PatternId = patternId,
                            ColorSchemeId = tagDto.ColorSchemeName != null && colorSchemeLookup.TryGetValue(tagDto.ColorSchemeName, out var colorSchemeId) ? colorSchemeId : null,
                            UserId = userId
                        };
                        
                        _context.Tags.Add(newTag);
                        result.Statistics.TagsImported++;
                    }
                    else
                    {
                        result.Statistics.TagsSkipped++;
                    }
                }

                await _context.SaveChangesAsync();

                // Step 5: Import activities with current user ID
                var tagLookup = await _context.Tags
                    .Where(t => t.UserId == userId && !t.IsRecordType)
                    .ToDictionaryAsync(t => t.TagName, t => t.Id);

                foreach (var activityDto in backup.Activities)
                {
                    if (!tagLookup.TryGetValue(activityDto.TagName, out var tagId))
                    {
                        result.Warnings.Add($"Skipping activity with unknown tag: {activityDto.TagName}");
                        result.Statistics.ActivitiesSkipped++;
                        continue;
                    }

                    _context.Activities.Add(new Activity
                    {
                        Description = activityDto.Description,
                        DateCreated = activityDto.DateCreated,
                        DateStarted = activityDto.DateStarted,
                        DateFinished = activityDto.DateFinished,
                        TagId = tagId,
                        UserId = userId
                    });
                    result.Statistics.ActivitiesImported++;
                }

                await _context.SaveChangesAsync();

                // Step 6: Record types with their fields and records
                await ImportRecordTypesAsync(backup.RecordTypes, result, userId);

                // Step 7: Import scan mappings
                foreach (var scanDto in backup.ScanMappings)
                {
                    if (!tagLookup.TryGetValue(scanDto.TagName, out var tagId))
                    {
                        result.Warnings.Add($"Skipping scan mapping '{scanDto.CodeValue}' - unknown tag '{scanDto.TagName}'");
                        result.Statistics.ScanMappingsSkipped++;
                        continue;
                    }

                    var exists = await _context.ScanMappings
                        .AnyAsync(sm => sm.CodeValue == scanDto.CodeValue && sm.UserId == userId);

                    if (exists)
                    {
                        result.Statistics.ScanMappingsSkipped++;
                        continue;
                    }

                    _context.ScanMappings.Add(new ScanMapping
                    {
                        CodeValue = scanDto.CodeValue,
                        CodeType = (Domain.Enums.CodeType)scanDto.CodeType,
                        TagId = tagId,
                        UserId = userId,
                        DisplayName = scanDto.DisplayName,
                        DefaultDescription = scanDto.DefaultDescription,
                        IsActive = scanDto.IsActive,
                        DateCreated = scanDto.DateCreated
                    });
                    result.Statistics.ScanMappingsImported++;
                }

                await _context.SaveChangesAsync();

                // Step 8: Tag Activity Relations rules, by tag name
                var importedRules = await ImportTagRulesAsync(backup.TagRules, result, userId);
                await ImportTagChecksAsync(backup.TagChecks, result, userId);
                await ImportTagTriggersAsync(backup.TagTriggers, result, userId);

                await transaction.CommitAsync();

                // Rule values are recomputed from the restored sources as their own step, after the
                // restore is safely committed.
                await RecomputeImportedRulesAsync(importedRules, result);

                result.Message = "Secure backup restored successfully. All data has been assigned to your user account.";
                
                _logger.LogInformation("Secure backup restore completed successfully");
            }
            catch
            {
                await transaction.RollbackAsync();

                throw;
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = $"Secure backup restore failed: {ex.Message}";
            result.Errors.Add(ex.Message);
            _logger.LogError(ex, "Secure backup restore failed");
        }

        return result;
    }

    /// <summary>
    /// Clears all data for the specified user only (preserves other users' data)
    /// </summary>
    public Task<int> ClearUserData(Guid userId)
    {
        return ClearDataAsync(userId);
    }

    private static List<ActivityBackup> CompressActivitiesToStreaks(List<ActivityBackup> activities)
    {
        if (activities.Count <= 1)
        {
            return activities;
        }

        var result = new List<ActivityBackup>();
        var sorted = activities
            .OrderBy(a => a.TagName, StringComparer.Ordinal)
            .ThenBy(a => a.DateStarted)
            .ToList();

        var streakStart = sorted[0];
        var streakEnd = streakStart.DateStarted.Date;

        for (int i = 1; i < sorted.Count; i++)
        {
            var current = sorted[i];
            var currentDate = current.DateStarted.Date;
            var isConsecutive = currentDate == streakEnd.AddDays(1);
            var isSameGroup = string.Equals(current.TagName, streakStart.TagName, StringComparison.Ordinal)
                && current.Description == streakStart.Description
                && current.DateFinished == streakStart.DateFinished;

            if (isConsecutive && isSameGroup)
            {
                streakEnd = currentDate;
            }
            else
            {
                EmitStreak(result, streakStart, streakEnd);
                streakStart = current;
                streakEnd = currentDate;
            }
        }

        EmitStreak(result, streakStart, streakEnd);

        return result;
    }

    private static void EmitStreak(List<ActivityBackup> result, ActivityBackup streakStart, DateTime streakEnd)
    {
        if (streakEnd > streakStart.DateStarted.Date)
        {
            result.Add(new ActivityBackup
            {
                DateCreated = streakStart.DateCreated,
                DateStarted = streakStart.DateStarted,
                DateFinished = streakStart.DateFinished,
                StreakEndDate = streakEnd,
                Description = streakStart.Description,
                TagName = streakStart.TagName
            });
        }
        else
        {
            result.Add(streakStart);
        }
    }
}
