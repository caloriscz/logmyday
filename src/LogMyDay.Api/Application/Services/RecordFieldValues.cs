using System.Globalization;
using LogMyDay.Domain.Constants;
using LogMyDay.Domain.Entities;

namespace LogMyDay.Api.Application.Services;

/// <summary>Names and values of record fields. A field is a tag named "{record type}: {field}", so
/// charts, statistics, rules and backups, which know tags by name, tell two record types' "Heart
/// rate" fields apart. Values are stored as the web UI writes them for the field's input type.</summary>
public static class RecordFieldValues
{
    public static string TagName(string recordTypeName, string fieldName) => $"{recordTypeName}: {fieldName}";

    /// <summary>The field's name within its record type.</summary>
    public static string FieldName(string recordTypeName, string tagName)
    {
        var prefix = recordTypeName + ": ";

        return tagName.StartsWith(prefix, StringComparison.Ordinal) ? tagName[prefix.Length..] : tagName;
    }

    /// <summary>The value as stored for the field, or null when it is empty (an empty value is
    /// not stored). Throws <see cref="ArgumentException"/> with a message naming the field.</summary>
    public static string? Normalize(Tag field, string fieldName, string? value, IReadOnlyCollection<TagOption>? options)
    {
        var (stored, problem) = Check(field, fieldName, value, options);

        return problem == null ? stored : throw new ArgumentException(problem);
    }

    /// <summary>The value as stored for the field (null when it is empty), or why it doesn't fit
    /// the field, in a sentence naming it.</summary>
    public static (string? Stored, string? Problem) Check(Tag field, string fieldName, string? value, IReadOnlyCollection<TagOption>? options)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return (null, null);
        }

        if (field.OptionListId != null && options != null)
        {
            var option = options.FirstOrDefault(o => string.Equals(o.Value, text, StringComparison.OrdinalIgnoreCase));

            return option != null ? (option.Value, null) : (null, $"'{text}' is not an option of {fieldName}.");
        }

        switch (field.InputTypeId)
        {
            case InputTypeIds.Integer:
            case InputTypeIds.StarRating:
            case InputTypeIds.StarRating10:
            case InputTypeIds.Percentage:
            case InputTypeIds.Score:
            case InputTypeIds.Score10:
                if (!TryReadNumber(text, out var whole))
                {
                    return (null, $"{fieldName} must be a number.");
                }

                if (Math.Abs(whole - Math.Round(whole)) > 1e-9)
                {
                    return (null, $"{fieldName} must be a whole number.");
                }

                return OutsideLimits(field, fieldName, whole) is { } wholeProblem
                    ? (null, wholeProblem)
                    : (Math.Round(whole).ToString(CultureInfo.InvariantCulture), null);
            case InputTypeIds.Decimal:
                if (!TryReadNumber(text, out var number))
                {
                    return (null, $"{fieldName} must be a number.");
                }

                return OutsideLimits(field, fieldName, number) is { } numberProblem
                    ? (null, numberProblem)
                    : (Math.Round(number, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture), null);
            case InputTypeIds.Boolean:
                return ActivityValueCodec.TryReadYesNo(text, out var yes)
                    ? (yes ? "true" : "false", null)
                    : (null, $"{fieldName} must be yes or no.");
            case InputTypeIds.Date:
                return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? (date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null)
                    : (null, $"{fieldName} must be a date (yyyy-MM-dd).");
            case InputTypeIds.Time:
                return TimeOnly.TryParseExact(text, ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                    ? (time.ToString("HH:mm", CultureInfo.InvariantCulture), null)
                    : (null, $"{fieldName} must be a time (HH:mm).");
            default:
                return (text, null);
        }
    }

    private static bool TryReadNumber(string text, out double number)
    {
        return ActivityValueCodec.TryReadNumber(text, out number) && double.IsFinite(number);
    }

    private static string? OutsideLimits(Tag field, string fieldName, double value)
    {
        if (field.MinValue.HasValue && value < field.MinValue.Value)
        {
            return $"{fieldName} must be at least {field.MinValue.Value.ToString(CultureInfo.InvariantCulture)}.";
        }

        if (field.MaxValue.HasValue && value > field.MaxValue.Value)
        {
            return $"{fieldName} must be at most {field.MaxValue.Value.ToString(CultureInfo.InvariantCulture)}.";
        }

        return null;
    }
}
