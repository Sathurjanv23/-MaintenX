namespace MaintenX.Api.Domain.MaintenanceSchedules;

public enum MaintenanceScheduleStatus
{
    Draft = 1,
    Active = 2,
    Paused = 3,
    Archived = 4
}

public enum MaintenanceRecurrenceType
{
    Calendar = 1,
    Runtime = 2
}

public enum CalendarRecurrenceFrequency
{
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
    Annual = 4
}

public enum EquipmentMeterUnit
{
    OperatingHours = 1,
    Cycles = 2,
    Miles = 3,
    Kilometers = 4,
    UnitsProduced = 5
}

public enum EquipmentMeterReadingKind
{
    Cumulative = 1,
    Incremental = 2,
    Reset = 3
}

public enum MaintenanceOccurrenceStatus
{
    Pending = 1,
    Generated = 2,
    Skipped = 3,
    Failed = 4
}

public enum TechnicianTeamStatus
{
    Active = 1,
    Archived = 2
}
