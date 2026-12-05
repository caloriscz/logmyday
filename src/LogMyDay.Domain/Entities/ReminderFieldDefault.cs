using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LogMyDay.Domain.Entities;

/// <summary>
/// A value that a reminder on a record type pre-fills in the record form it opens, for one field
/// of that type. It overrides the field's own default; the user can still change it before saving.
/// Stored as a value of the field would be. Deleting the reminder or the field deletes it.
/// </summary>
public class ReminderFieldDefault
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public Guid UserId { get; set; }

    public int ReminderId { get; set; }

    [ForeignKey(nameof(ReminderId))]
    public Reminder? Reminder { get; set; }

    /// <summary>The field: a tag of the reminder's record type.</summary>
    public int FieldTagId { get; set; }

    [ForeignKey(nameof(FieldTagId))]
    public Tag? FieldTag { get; set; }

    public required string Value { get; set; }
}
