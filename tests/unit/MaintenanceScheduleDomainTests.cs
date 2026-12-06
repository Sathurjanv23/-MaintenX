namespace MaintenX.UnitTests;

using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.WorkOrders;
using Xunit;

public sealed class MaintenanceScheduleDomainTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid SiteId = Guid.NewGuid();
    private static readonly Guid AssetId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void CalendarRule_ValidAndInvalidInputs_EnforcedStrictly()
    {
        var weeklyMask = CalendarRecurrenceRule.BuildDaysOfWeekMask([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]);
        var rule = CalendarRecurrenceRule.Create(
            CalendarRecurrenceFrequency.Weekly,
            interval: 2,
            daysOfWeekMask: weeklyMask,
            timeOfDayMinutes: 540,
            timeZoneId: "America/New_York",
            maxCatchUpOccurrences: 6);

        Assert.True(rule.IncludesDayOfWeek(DayOfWeek.Monday));
        Assert.False(rule.IncludesDayOfWeek(DayOfWeek.Tuesday));
        Assert.Equal("America/New_York", rule.TimeZoneId);

        Assert.Throws<ArgumentException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Weekly, daysOfWeekMask: 0));
        Assert.Throws<ArgumentException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Daily, daysOfWeekMask: weeklyMask));
        Assert.Throws<ArgumentException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Daily, dayOfMonth: 15));
        Assert.Throws<ArgumentException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Monthly, monthOfYear: 6));
        Assert.Throws<ArgumentException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Daily, timeZoneId: "Invalid/Zone_XYZ"));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Daily, interval: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Daily, timeOfDayMinutes: 1440));
    }

    [Fact]
    public void RuntimeRule_AndRuntimeSchedule_RequireAssetAndPositiveThreshold()
    {
        var rule = RuntimeRecurrenceRule.Create(EquipmentMeterUnit.OperatingHours, 250.5m, 1000m);
        Assert.Equal(250.5m, rule.ThresholdInterval);
        Assert.Equal(1000m, rule.StartingBaselineReading);

        Assert.Throws<ArgumentOutOfRangeException>(() => RuntimeRecurrenceRule.Create(EquipmentMeterUnit.Cycles, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => RuntimeRecurrenceRule.Create(EquipmentMeterUnit.Cycles, 10m, -1m));

        Assert.Throws<ArgumentException>(() => MaintenanceSchedule.CreateRuntime(
            TenantId, "pm-01", "Pump Service", "Inspect seals", null,
            WorkOrderCategory.Preventive, WorkOrderPriority.Medium, 60,
            SiteId, null, null, null, Guid.Empty, null, null, null,
            rule, Now, null, UserId, Now));

        var sched = MaintenanceSchedule.CreateRuntime(
            TenantId, " pm-01 ", "Pump Service", "Inspect seals", "Lockout/Tagout required",
            WorkOrderCategory.Preventive, WorkOrderPriority.High, 90,
            SiteId, null, null, null, AssetId, null, null, null,
            rule, Now, null, UserId, Now, activateImmediately: true);

        Assert.Equal("PM-01", sched.Code);
        Assert.Equal(MaintenanceScheduleStatus.Active, sched.Status);
        Assert.Equal(1250.5m, sched.NextRuntimeThreshold);
        Assert.Equal(1, sched.RuntimeEpoch);
    }

    [Fact]
    public void ScheduleLifecycle_DraftActivatePauseResumeArchive_EnforcesTransitions()
    {
        var rule = CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Monthly, dayOfMonth: 15);
        var sched = MaintenanceSchedule.CreateCalendar(
            TenantId, "hvac-m", "Monthly Filter Check", "Replace pre-filters", "Wear PPE",
            WorkOrderCategory.Preventive, WorkOrderPriority.Medium, 45, 3,
            SiteId, null, null, null, AssetId, null, null, null,
            rule, Now, Now.AddYears(1), UserId, Now);

        Assert.Equal(MaintenanceScheduleStatus.Draft, sched.Status);
        Assert.Throws<InvalidOperationException>(() => sched.Pause(Now));
        Assert.Throws<InvalidOperationException>(() => sched.Resume(null, Now));

        sched.Activate(Now.AddDays(5), Now);
        Assert.Equal(MaintenanceScheduleStatus.Active, sched.Status);
        Assert.Equal(Now.AddDays(5), sched.NextDueAtUtc);

        Assert.True(sched.Pause(Now.AddDays(1)));
        Assert.False(sched.Pause(Now.AddDays(1)));
        Assert.Equal(MaintenanceScheduleStatus.Paused, sched.Status);

        Assert.True(sched.Resume(Now.AddDays(10), Now.AddDays(2)));
        Assert.Equal(MaintenanceScheduleStatus.Active, sched.Status);
        Assert.Equal(Now.AddDays(10), sched.NextDueAtUtc);

        Assert.True(sched.Archive(Now.AddDays(3)));
        Assert.Null(sched.NextDueAtUtc);
        Assert.Throws<InvalidOperationException>(() => sched.Activate(Now.AddDays(4), Now.AddDays(4)));
        Assert.Throws<InvalidOperationException>(() => sched.UpdateMetadata(
            "New", "Desc", null, WorkOrderCategory.Preventive, WorkOrderPriority.Low, null, 0, null, null, null, null, Now.AddDays(4)));
    }

    [Fact]
    public void Checklist_Occurrence_MeterReading_AndTeam_EnforceInvariants()
    {
        var checklist = MaintenanceChecklist.Create(
            TenantId,
            "Chiller PM",
            "Quarterly inspection",
            "Verify isolation valve closed",
            [("Check oil level", "Must be in green zone", true), ("Clean condenser", null, false)],
            Now);

        Assert.Equal(2, checklist.Items.Count);
        Assert.True(checklist.Archive(Now.AddMinutes(5)));
        Assert.Throws<InvalidOperationException>(() => checklist.Update("X", null, null, null, Now.AddMinutes(6)));
        Assert.True(checklist.Restore(Now.AddMinutes(7)));

        var occ = MaintenanceScheduleOccurrence.CreatePending(TenantId, Guid.NewGuid(), "CAL:2026-12-01T08:00:00Z", 1, Now, null, Now);
        var woId = Guid.NewGuid();
        occ.MarkGenerated(woId, Now.AddMinutes(1));
        occ.MarkGenerated(woId, Now.AddMinutes(2)); // idempotent for same WO
        Assert.Throws<InvalidOperationException>(() => occ.MarkGenerated(Guid.NewGuid(), Now.AddMinutes(3)));

        var reading = EquipmentMeterReading.Create(
            TenantId, AssetId, SiteId, EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative,
            1500.25m, 1500.25m, 1, UserId, Now, Now, "idem-1", "Routine log");
        Assert.Equal(1500.25m, reading.CumulativeTotal);

        var team = TechnicianTeam.Create(TenantId, "HVAC Night Shift", "24/7 response", SiteId, Now);
        var member = TechnicianTeamMember.Add(TenantId, team.Id, Guid.NewGuid(), UserId, true, Now);
        Assert.True(member.IsActive);
        member.Remove(Now.AddHours(1));
        Assert.False(member.IsActive);
        Assert.NotNull(member.RemovedAtUtc);
    }
}
