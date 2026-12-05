using LogMyDay.Shared.DTOs;

namespace LogMyDay.UI.Services;

/// <summary>The values a new record's form starts with: each field's default, which the user can
/// change or clear before saving. Saving stores what the form shows. A record that already exists,
/// such as the day's record of a "once per day" type, shows only its stored values instead.</summary>
public static class RecordPrefill
{
    /// <summary>Field tag id → the field's default, or null when it has none.</summary>
    public static Dictionary<int, string?> NewRecord(RecordTypeResponse type)
    {
        return type.Fields.ToDictionary(
            f => f.TagId,
            f => string.IsNullOrWhiteSpace(f.DefaultValue) ? null : f.DefaultValue);
    }
}
