using LogMyDay.Shared.DTOs;

namespace LogMyDay.UI.Services;

/// <summary>The values a new record's form starts with: the value the reminder that opened it
/// pre-fills, else the field's default, which the user can change or clear before saving. Saving
/// stores what the form shows. A record that already exists, such as the day's record of a "once
/// per day" type, shows only its stored values instead.</summary>
public static class RecordPrefill
{
    /// <summary>Field tag id → the reminder's value, else the field's default, or null when there
    /// is neither. Reminder values of fields the type no longer has are ignored.</summary>
    public static Dictionary<int, string?> NewRecord(RecordTypeResponse type, IEnumerable<RecordFieldDefault>? reminderValues = null)
    {
        var values = type.Fields.ToDictionary(
            f => f.TagId,
            f => string.IsNullOrWhiteSpace(f.DefaultValue) ? null : f.DefaultValue);
        foreach (var value in reminderValues ?? [])
        {
            if (values.ContainsKey(value.TagId) && !string.IsNullOrWhiteSpace(value.Value))
            {
                values[value.TagId] = value.Value;
            }
        }

        return values;
    }
}
