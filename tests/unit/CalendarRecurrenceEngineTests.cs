namespace MaintenX.UnitTests;

using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Domain.MaintenanceSchedules;
using Xunit;

public sealed class CalendarRecurrenceEngineTests
{
    private readonly CalendarRecurrenceEngine _engine = new();

    [Fact]
    public void DailyAndWeeklyMultiDay_RespectIntervalsAndOrder()
    {
        var start = new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc); // Monday
        var mask = CalendarRecurrenceRule.BuildDaysOfWeekMask([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]);
        var rule = CalendarRecurrenceRule.Create(
            CalendarRecurrenceFrequency.Weekly,
            interval: 2,
            daysOfWeekMask: mask,
            timeOfDayMinutes: 8 * 60,
            timeZoneId: "UTC");

        var first = _engine.ComputeInitialDueAtUtc(rule, start, null);
        Assert.Equal(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc), first);

        var second = _engine.ComputeNextDueAtUtc(rule, first!.Value, start, null);
        Assert.Equal(new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc), second); // Wed

        var third = _engine.ComputeNextDueAtUtc(rule, second!.Value, start, null);
        Assert.Equal(new DateTime(2026, 12, 11, 8, 0, 0, DateTimeKind.Utc), third); // Fri

        var fourth = _engine.ComputeNextDueAtUtc(rule, third!.Value, start, null);
        Assert.Equal(new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc), fourth); // Monday 2 weeks later
    }

    [Fact]
    public void MonthlyMonthEndAndAnnualLeapYear_ClampSafelyWithoutDrifting()
    {
        var janStart = new DateTime(2024, 1, 31, 9, 0, 0, DateTimeKind.Utc);
        var monthly = CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Monthly, interval: 1, dayOfMonth: 31, timeOfDayMinutes: 9 * 60);

        var occ1 = _engine.ComputeInitialDueAtUtc(monthly, janStart, null);
        Assert.Equal(new DateTime(2024, 1, 31, 9, 0, 0, DateTimeKind.Utc), occ1);

        var occ2 = _engine.ComputeNextDueAtUtc(monthly, occ1!.Value, janStart, null);
        Assert.Equal(new DateTime(2024, 2, 29, 9, 0, 0, DateTimeKind.Utc), occ2); // Leap year Feb 29

        var occ3 = _engine.ComputeNextDueAtUtc(monthly, occ2!.Value, janStart, null);
        Assert.Equal(new DateTime(2024, 3, 31, 9, 0, 0, DateTimeKind.Utc), occ3); // Recovers to 31

        var leapRule = CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Annual, interval: 1, dayOfMonth: 29, monthOfYear: 2, timeOfDayMinutes: 10 * 60);
        var y2024 = _engine.ComputeInitialDueAtUtc(leapRule, janStart, null);
        Assert.Equal(new DateTime(2024, 2, 29, 10, 0, 0, DateTimeKind.Utc), y2024);

        var y2025 = _engine.ComputeNextDueAtUtc(leapRule, y2024!.Value, janStart, null);
        Assert.Equal(new DateTime(2025, 2, 28, 10, 0, 0, DateTimeKind.Utc), y2025);
    }

    [Fact]
    public void DstSpringForwardAndFallBack_ResolveDeterministically()
    {
        // America/New_York springs forward on 2026-03-08 at 02:00 -> 03:00
        var springRule = CalendarRecurrenceRule.Create(
            CalendarRecurrenceFrequency.Daily,
            interval: 1,
            timeOfDayMinutes: 2 * 60 + 30, // 02:30 local (invalid on 2026-03-08)
            timeZoneId: "America/New_York");

        var springStart = new DateTime(2026, 3, 8, 5, 0, 0, DateTimeKind.Utc);
        var springDue = _engine.ComputeInitialDueAtUtc(springRule, springStart, null);
        // 03:00 EDT = 07:00 UTC
        Assert.Equal(new DateTime(2026, 3, 8, 7, 0, 0, DateTimeKind.Utc), springDue);

        // America/New_York falls back on 2026-11-01 at 02:00 -> 01:00
        var fallRule = CalendarRecurrenceRule.Create(
            CalendarRecurrenceFrequency.Daily,
            interval: 1,
            timeOfDayMinutes: 1 * 60 + 30, // 01:30 local (ambiguous on 2026-11-01)
            timeZoneId: "America/New_York");

        var fallStart = new DateTime(2026, 11, 1, 4, 0, 0, DateTimeKind.Utc);
        var fallDue = _engine.ComputeInitialDueAtUtc(fallRule, fallStart, null);
        // Earliest 01:30 is EDT (-04:00) = 05:30 UTC
        Assert.Equal(new DateTime(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc), fallDue);
    }

    [Fact]
    public void CollectDueOccurrences_CapsCatchUpAndAdvancesCursor_AndResumeSkipsPausedWindow()
    {
        var start = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var rule = CalendarRecurrenceRule.Create(
            CalendarRecurrenceFrequency.Daily,
            interval: 1,
            timeOfDayMinutes: 8 * 60,
            maxCatchUpOccurrences: 3);

        var cutoff = new DateTime(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc);
        var (due, next) = _engine.CollectDueOccurrences(rule, start, start, null, cutoff);

        Assert.Equal(3, due.Count);
        Assert.Equal(new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc), due[0]);
        Assert.Equal(new DateTime(2026, 1, 3, 8, 0, 0, DateTimeKind.Utc), due[2]);
        Assert.NotNull(next);
        Assert.True(next!.Value > cutoff);

        var resumed = _engine.ComputeResumeDueAtUtc(rule, start, null, new DateTime(2026, 1, 20, 9, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 1, 21, 8, 0, 0, DateTimeKind.Utc), resumed);
    }
}
