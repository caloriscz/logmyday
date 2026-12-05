using LogMyDay.Domain.Constants;
using LogMyDay.Shared.DTOs;
using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

public class RecordPrefillTests
{
    [Fact]
    public void ANewRecord_StartsWithEachFieldsDefault_AndEmptyWhereThereIsNone()
    {
        var type = BloodPressure();

        var values = RecordPrefill.NewRecord(type);

        Assert.Equal("120", values[10]);
        Assert.Equal("left", values[11]);
        Assert.Null(values[12]);
        Assert.Null(values[13]);
    }

    [Fact]
    public void AReminderValue_OverridesTheFieldsDefault_AndAFieldItLeavesOutKeepsIts()
    {
        var reminderValues = new List<RecordFieldDefault>
        {
            new() { TagId = 11, Value = "right" },
            new() { TagId = 12, Value = "70" },
            new() { TagId = 13, Value = " " },
            new() { TagId = 99, Value = "gone" }
        };

        var values = RecordPrefill.NewRecord(BloodPressure(), reminderValues);

        Assert.Equal("120", values[10]);
        Assert.Equal("right", values[11]);
        Assert.Equal("70", values[12]);
        Assert.Null(values[13]);
        Assert.False(values.ContainsKey(99));
    }

    private static RecordTypeResponse BloodPressure()
    {
        return new RecordTypeResponse
        {
            Id = 1,
            Name = "Blood pressure",
            Fields =
            [
                new RecordFieldResponse { TagId = 10, Name = "Systolic", TagName = "Blood pressure: Systolic", InputTypeId = InputTypeIds.Integer, DefaultValue = "120" },
                new RecordFieldResponse { TagId = 11, Name = "Arm", TagName = "Blood pressure: Arm", InputTypeId = InputTypeIds.String, OptionListId = 3, DefaultValue = "left" },
                new RecordFieldResponse { TagId = 12, Name = "Pulse", TagName = "Blood pressure: Pulse", InputTypeId = InputTypeIds.Integer },
                new RecordFieldResponse { TagId = 13, Name = "Note", TagName = "Blood pressure: Note", InputTypeId = InputTypeIds.String, DefaultValue = " " }
            ]
        };
    }
}
