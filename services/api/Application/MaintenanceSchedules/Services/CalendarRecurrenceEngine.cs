namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using MaintenX.Api.Domain.MaintenanceSchedules;

public interface ICalendarRecurrenceEngine
{
    DateTime? ComputeInitialDueAtUtc(CalendarRecurrenceRule rule, DateTime startAtUtc, DateTime? endAtUtc);
    DateTime? ComputeNextDueAtUtc(CalendarRecurrenceRule rule, DateTime currentDueAtUtc, DateTime startAtUtc, DateTime? endAtUtc);
    DateTime? ComputeResumeDueAtUtc(CalendarRecurrenceRule rule, DateTime startAtUtc, DateTime? endAtUtc, DateTime resumedAtUtc);
    (IReadOnlyList<DateTime> DueOccurrences, DateTime? NextDueAtUtc) CollectDueOccurrences(
        CalendarRecurrenceRule rule,
        DateTime? nextDueAtUtc,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        DateTime triggerCutoffUtc);
    IReadOnlyList<DateTime> PreviewUpcoming(
        CalendarRecurrenceRule rule,
        DateTime? nextDueAtUtc,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        DateTime fromUtc,
        int count);
}

/// <summary>
/// Deterministic calendar recurrence calculator supporting Daily, Weekly, Monthly, and Annual rules
/// with IANA/Windows timezone conversion, DST gap/ambiguity handling, month-end clamping, and leap years.
/// </summary>
public sealed class CalendarRecurrenceEngine : ICalendarRecurrenceEngine
{
    public DateTime? ComputeInitialDueAtUtc(CalendarRecurrenceRule rule, DateTime startAtUtc, DateTime? endAtUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var startUtc = EnsureUtc(startAtUtc);
        var endUtc = endAtUtc.HasValue ? EnsureUtc(endAtUtc.Value) : (DateTime?)null;
        var tz = TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId);

        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);
        var startDate = DateOnly.FromDateTime(startLocal);
        var anchorTime = new TimeOnly(rule.TimeOfDayMinutes / 60, rule.TimeOfDayMinutes % 60);

        DateOnly candidateDate = rule.Frequency switch
        {
            CalendarRecurrenceFrequency.Daily => startDate,
            CalendarRecurrenceFrequency.Weekly => FindFirstWeeklyDateOnOrAfter(rule, startDate),
            CalendarRecurrenceFrequency.Monthly => ClampDay(startDate.Year, startDate.Month, rule.DayOfMonth ?? startDate.Day),
            CalendarRecurrenceFrequency.Annual => ClampDay(startDate.Year, rule.MonthOfYear ?? startDate.Month, rule.DayOfMonth ?? startDate.Day),
            _ => throw new ArgumentOutOfRangeException(nameof(rule))
        };

        var candidateUtc = ResolveLocalToUtc(tz, candidateDate, anchorTime);
        if (candidateUtc < startUtc)
        {
            candidateUtc = StepForward(rule, tz, candidateDate, startDate, anchorTime);
        }

        return endUtc.HasValue && candidateUtc > endUtc.Value ? null : candidateUtc;
    }

    public DateTime? ComputeNextDueAtUtc(CalendarRecurrenceRule rule, DateTime currentDueAtUtc, DateTime startAtUtc, DateTime? endAtUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var currentUtc = EnsureUtc(currentDueAtUtc);
        var startUtc = EnsureUtc(startAtUtc);
        var endUtc = endAtUtc.HasValue ? EnsureUtc(endAtUtc.Value) : (DateTime?)null;
        var tz = TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId);

        var currentLocal = TimeZoneInfo.ConvertTimeFromUtc(currentUtc, tz);
        var currentDate = DateOnly.FromDateTime(currentLocal);
        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);
        var anchorDate = DateOnly.FromDateTime(startLocal);
        var anchorTime = new TimeOnly(rule.TimeOfDayMinutes / 60, rule.TimeOfDayMinutes % 60);

        var nextUtc = StepForward(rule, tz, currentDate, anchorDate, anchorTime);
        if (nextUtc <= currentUtc)
        {
            // Safety guard in extreme timezone transitions
            nextUtc = StepForward(rule, tz, currentDate.AddDays(1), anchorDate, anchorTime);
        }

        return endUtc.HasValue && nextUtc > endUtc.Value ? null : nextUtc;
    }

    public DateTime? ComputeResumeDueAtUtc(CalendarRecurrenceRule rule, DateTime startAtUtc, DateTime? endAtUtc, DateTime resumedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var resumedUtc = EnsureUtc(resumedAtUtc);
        var startUtc = EnsureUtc(startAtUtc);
        var endUtc = endAtUtc.HasValue ? EnsureUtc(endAtUtc.Value) : (DateTime?)null;
        if (endUtc.HasValue && resumedUtc > endUtc.Value) return null;

        var candidate = ComputeInitialDueAtUtc(rule, startUtc, endUtc);
        var guard = 0;
        while (candidate.HasValue && candidate.Value < resumedUtc && guard++ < 50000)
        {
            candidate = ComputeNextDueAtUtc(rule, candidate.Value, startUtc, endUtc);
        }

        return candidate;
    }

    public (IReadOnlyList<DateTime> DueOccurrences, DateTime? NextDueAtUtc) CollectDueOccurrences(
        CalendarRecurrenceRule rule,
        DateTime? nextDueAtUtc,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        DateTime triggerCutoffUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (!nextDueAtUtc.HasValue) return (Array.Empty<DateTime>(), null);

        var cutoff = EnsureUtc(triggerCutoffUtc);
        var startUtc = EnsureUtc(startAtUtc);
        var endUtc = endAtUtc.HasValue ? EnsureUtc(endAtUtc.Value) : (DateTime?)null;

        var results = new List<DateTime>();
        DateTime? cursor = EnsureUtc(nextDueAtUtc.Value);

        while (cursor.HasValue && cursor.Value <= cutoff && results.Count < rule.MaxCatchUpOccurrences)
        {
            if (endUtc.HasValue && cursor.Value > endUtc.Value)
            {
                cursor = null;
                break;
            }

            results.Add(cursor.Value);
            cursor = ComputeNextDueAtUtc(rule, cursor.Value, startUtc, endUtc);
        }

        // If catch-up cap was hit and more past-due occurrences remain behind cutoff,
        // fast-forward cursor to the next occurrence after cutoff to prevent infinite backlog loops.
        if (cursor.HasValue && cursor.Value <= cutoff && results.Count >= rule.MaxCatchUpOccurrences)
        {
            cursor = ComputeResumeDueAtUtc(rule, startUtc, endUtc, cutoff.AddTicks(1));
        }

        return (results, cursor);
    }

    public IReadOnlyList<DateTime> PreviewUpcoming(
        CalendarRecurrenceRule rule,
        DateTime? nextDueAtUtc,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        DateTime fromUtc,
        int count)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (count <= 0) return Array.Empty<DateTime>();
        var cappedCount = Math.Min(count, 100);

        var startUtc = EnsureUtc(startAtUtc);
        var endUtc = endAtUtc.HasValue ? EnsureUtc(endAtUtc.Value) : (DateTime?)null;
        var from = EnsureUtc(fromUtc);

        var cursor = nextDueAtUtc.HasValue
            ? EnsureUtc(nextDueAtUtc.Value)
            : ComputeInitialDueAtUtc(rule, startUtc, endUtc);

        var guard = 0;
        while (cursor.HasValue && cursor.Value < from && guard++ < 50000)
        {
            cursor = ComputeNextDueAtUtc(rule, cursor.Value, startUtc, endUtc);
        }

        var list = new List<DateTime>(cappedCount);
        while (cursor.HasValue && list.Count < cappedCount)
        {
            if (endUtc.HasValue && cursor.Value > endUtc.Value) break;
            list.Add(cursor.Value);
            cursor = ComputeNextDueAtUtc(rule, cursor.Value, startUtc, endUtc);
        }

        return list;
    }

    private static DateTime StepForward(
        CalendarRecurrenceRule rule,
        TimeZoneInfo tz,
        DateOnly currentDate,
        DateOnly anchorDate,
        TimeOnly anchorTime)
    {
        DateOnly nextDate = rule.Frequency switch
        {
            CalendarRecurrenceFrequency.Daily => currentDate.AddDays(rule.Interval),
            CalendarRecurrenceFrequency.Weekly => StepWeekly(rule, currentDate),
            CalendarRecurrenceFrequency.Monthly => StepMonthly(rule, currentDate, anchorDate),
            CalendarRecurrenceFrequency.Annual => StepAnnual(rule, currentDate, anchorDate),
            _ => throw new ArgumentOutOfRangeException(nameof(rule))
        };

        return ResolveLocalToUtc(tz, nextDate, anchorTime);
    }

    private static DateOnly FindFirstWeeklyDateOnOrAfter(CalendarRecurrenceRule rule, DateOnly startDate)
    {
        for (var i = 0; i < 7; i++)
        {
            var candidate = startDate.AddDays(i);
            if (rule.IncludesDayOfWeek(candidate.DayOfWeek))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Weekly recurrence rule has no valid days selected.");
    }

    private static DateOnly StepWeekly(CalendarRecurrenceRule rule, DateOnly currentDate)
    {
        // Search remaining days in the current Sunday..Saturday week
        var daysUntilEndOfWeek = 6 - (int)currentDate.DayOfWeek;
        for (var offset = 1; offset <= daysUntilEndOfWeek; offset++)
        {
            var candidate = currentDate.AddDays(offset);
            if (rule.IncludesDayOfWeek(candidate.DayOfWeek))
            {
                return candidate;
            }
        }

        // Jump to Sunday of the next active week (Interval weeks ahead of current week's Sunday)
        var currentWeekSunday = currentDate.AddDays(-(int)currentDate.DayOfWeek);
        var nextWeekSunday = currentWeekSunday.AddDays(7 * rule.Interval);
        return FindFirstWeeklyDateOnOrAfter(rule, nextWeekSunday);
    }

    private static DateOnly StepMonthly(CalendarRecurrenceRule rule, DateOnly currentDate, DateOnly anchorDate)
    {
        var targetDay = rule.DayOfMonth ?? anchorDate.Day;
        var nextMonth = new DateOnly(currentDate.Year, currentDate.Month, 1).AddMonths(rule.Interval);
        return ClampDay(nextMonth.Year, nextMonth.Month, targetDay);
    }

    private static DateOnly StepAnnual(CalendarRecurrenceRule rule, DateOnly currentDate, DateOnly anchorDate)
    {
        var targetMonth = rule.MonthOfYear ?? anchorDate.Month;
        var targetDay = rule.DayOfMonth ?? anchorDate.Day;
        var nextYear = currentDate.Year + rule.Interval;
        return ClampDay(nextYear, targetMonth, targetDay);
    }

    private static DateOnly ClampDay(int year, int month, int day)
    {
        var maxDay = DateTime.DaysInMonth(year, month);
        return new DateOnly(year, month, Math.Min(day, maxDay));
    }

    private static DateTime ResolveLocalToUtc(TimeZoneInfo tz, DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);

        // DST Spring-Forward gap: advance minute-by-minute (bounded to 180 mins) to first valid local wall time
        var guard = 0;
        while (tz.IsInvalidTime(local) && guard++ < 180)
        {
            local = local.AddMinutes(1);
        }

        if (tz.IsAmbiguousTime(local))
        {
            // Larger UTC offset corresponds to the earlier chronological instant of the repeated hour
            var offsets = tz.GetAmbiguousTimeOffsets(local);
            var earliestOffset = offsets.Max();
            return new DateTimeOffset(local, earliestOffset).UtcDateTime;
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc);
}
