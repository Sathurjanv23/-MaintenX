namespace MaintenX.Api.Domain.MaintenanceSchedules;

using MaintenX.Api.Domain.Assets;

/// <summary>
/// Immutable calendar recurrence definition for preventive maintenance schedules.
/// </summary>
public sealed class CalendarRecurrenceRule
{
    public const int MaxInterval = 365;
    public const int MaxTimeZoneIdLength = 100;
    public const int DefaultMaxCatchUpOccurrences = 12;
    public const int MaxAllowedCatchUpOccurrences = 100;
    public const int AllDaysOfWeekMask = 0b1111111; // Sunday (1<<0) .. Saturday (1<<6)

    public CalendarRecurrenceFrequency Frequency { get; private set; }
    public int Interval { get; private set; }
    public int DaysOfWeekMask { get; private set; }
    public int? DayOfMonth { get; private set; }
    public int? MonthOfYear { get; private set; }
    public int TimeOfDayMinutes { get; private set; }
    public string TimeZoneId { get; private set; } = "UTC";
    public int MaxCatchUpOccurrences { get; private set; } = DefaultMaxCatchUpOccurrences;

    public CalendarRecurrenceRule()
    {
    }

    private CalendarRecurrenceRule(
        CalendarRecurrenceFrequency frequency,
        int interval,
        int daysOfWeekMask,
        int? dayOfMonth,
        int? monthOfYear,
        int timeOfDayMinutes,
        string timeZoneId,
        int maxCatchUpOccurrences)
    {
        Frequency = frequency;
        Interval = interval;
        DaysOfWeekMask = daysOfWeekMask;
        DayOfMonth = dayOfMonth;
        MonthOfYear = monthOfYear;
        TimeOfDayMinutes = timeOfDayMinutes;
        TimeZoneId = timeZoneId;
        MaxCatchUpOccurrences = maxCatchUpOccurrences;
    }

    public static CalendarRecurrenceRule Create(
        CalendarRecurrenceFrequency frequency,
        int interval = 1,
        int daysOfWeekMask = 0,
        int? dayOfMonth = null,
        int? monthOfYear = null,
        int timeOfDayMinutes = 480, // 08:00 local time
        string? timeZoneId = "UTC",
        int maxCatchUpOccurrences = DefaultMaxCatchUpOccurrences)
    {
        if (!Enum.IsDefined(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), "Invalid calendar recurrence frequency.");

        if (interval < 1 || interval > MaxInterval)
            throw new ArgumentOutOfRangeException(nameof(interval), $"Interval must be between 1 and {MaxInterval}.");

        if (timeOfDayMinutes < 0 || timeOfDayMinutes >= 24 * 60)
            throw new ArgumentOutOfRangeException(nameof(timeOfDayMinutes), "TimeOfDayMinutes must be between 0 and 1439.");

        if (maxCatchUpOccurrences < 1 || maxCatchUpOccurrences > MaxAllowedCatchUpOccurrences)
            throw new ArgumentOutOfRangeException(nameof(maxCatchUpOccurrences), $"MaxCatchUpOccurrences must be between 1 and {MaxAllowedCatchUpOccurrences}.");

        var tz = MaintenanceDomainHelpers.NormalizeOptionalText(timeZoneId, MaxTimeZoneIdLength, nameof(timeZoneId)) ?? "UTC";
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(tz);
        }
        catch (TimeZoneNotFoundException ex)
        {
            throw new ArgumentException($"Time zone '{tz}' is not valid.", nameof(timeZoneId), ex);
        }
        catch (InvalidTimeZoneException ex)
        {
            throw new ArgumentException($"Time zone '{tz}' is invalid.", nameof(timeZoneId), ex);
        }

        if (frequency == CalendarRecurrenceFrequency.Weekly)
        {
            if (daysOfWeekMask <= 0 || (daysOfWeekMask & ~AllDaysOfWeekMask) != 0)
                throw new ArgumentException("Weekly recurrence requires at least one valid day of week in DaysOfWeekMask.", nameof(daysOfWeekMask));
        }
        else if (daysOfWeekMask != 0)
        {
            throw new ArgumentException("DaysOfWeekMask is only valid for Weekly recurrence.", nameof(daysOfWeekMask));
        }

        if (dayOfMonth.HasValue)
        {
            if (frequency is not (CalendarRecurrenceFrequency.Monthly or CalendarRecurrenceFrequency.Annual))
                throw new ArgumentException("DayOfMonth is only valid for Monthly or Annual recurrence.", nameof(dayOfMonth));
            if (dayOfMonth.Value < 1 || dayOfMonth.Value > 31)
                throw new ArgumentOutOfRangeException(nameof(dayOfMonth), "DayOfMonth must be between 1 and 31.");
        }

        if (monthOfYear.HasValue)
        {
            if (frequency != CalendarRecurrenceFrequency.Annual)
                throw new ArgumentException("MonthOfYear is only valid for Annual recurrence.", nameof(monthOfYear));
            if (monthOfYear.Value < 1 || monthOfYear.Value > 12)
                throw new ArgumentOutOfRangeException(nameof(monthOfYear), "MonthOfYear must be between 1 and 12.");
        }

        return new CalendarRecurrenceRule(
            frequency, interval, daysOfWeekMask, dayOfMonth, monthOfYear, timeOfDayMinutes, tz, maxCatchUpOccurrences);
    }

    public static int BuildDaysOfWeekMask(IEnumerable<DayOfWeek> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var mask = 0;
        foreach (var d in days)
        {
            mask |= 1 << (int)d;
        }
        return mask;
    }

    public bool IncludesDayOfWeek(DayOfWeek day) => (DaysOfWeekMask & (1 << (int)day)) != 0;
}
