using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using LogMyDay.UI.Services;

namespace LogMyDay.App.Tests;

public class TodoAlarmTimesTests
{
    private static readonly DateTime Morning = new(2026, 12, 7, 8, 0, 0);
    private static readonly DateTime Evening = new(2026, 12, 7, 20, 0, 0);

    private static TodoItemResponse Todo(
        string? notifyAt = "09:30",
        bool isDone = false,
        bool isSkipped = false,
        DateTime? startDate = null,
        RecurrenceType recurrence = RecurrenceType.None) => new()
    {
        Id = 5,
        Title = "Call the pharmacy",
        NotifyAt = notifyAt == null ? null : TimeOnly.Parse(notifyAt),
        IsDone = isDone,
        IsSkipped = isSkipped,
        StartDate = startDate,
        RecurrenceType = recurrence
    };

    [Fact]
    public void AnOpenTodo_RingsTodayWhileItsTimeIsAhead_ThenTomorrow()
    {
        Assert.Equal(new DateTime(2026, 12, 7, 9, 30, 0), TodoAlarmTimes.Next(Todo(), Morning));
        Assert.Equal(new DateTime(2026, 12, 8, 9, 30, 0), TodoAlarmTimes.Next(Todo(), Evening));
    }

    [Fact]
    public void ATodoWithoutATime_OrADoneOneTimeTodo_DoesNotRing()
    {
        Assert.Null(TodoAlarmTimes.Next(Todo(notifyAt: null), Morning));
        Assert.Null(TodoAlarmTimes.Next(Todo(isDone: true), Morning));
    }

    [Fact]
    public void ARecurringTodo_DoneOrSkippedToday_RingsTomorrow()
    {
        Assert.Equal(new DateTime(2026, 12, 8, 9, 30, 0), TodoAlarmTimes.Next(Todo(isDone: true, recurrence: RecurrenceType.Daily), Morning));
        Assert.Equal(new DateTime(2026, 12, 8, 9, 30, 0), TodoAlarmTimes.Next(Todo(isSkipped: true, recurrence: RecurrenceType.Weekly), Morning));
    }

    [Fact]
    public void ATodoStartingLater_FirstRingsOnItsStartDate()
    {
        Assert.Equal(new DateTime(2026, 12, 10, 9, 30, 0), TodoAlarmTimes.Next(Todo(startDate: new DateTime(2026, 12, 10, 14, 0, 0)), Morning));
        Assert.Equal(new DateTime(2026, 12, 7, 9, 30, 0), TodoAlarmTimes.Next(Todo(startDate: new DateTime(2026, 12, 7, 14, 0, 0)), Morning));
    }

    [Fact]
    public void TodoCodes_StayOutOfTheReminderIdRange()
    {
        Assert.Equal(1_000_000_005, TodoAlarmTimes.Code(5));
        Assert.True(TodoAlarmTimes.Code(1) > 100_000_000);
    }
}
