namespace MaintenX.Api.Domain.MaintenanceSchedules;

/// <summary>
/// Immutable meter/runtime threshold recurrence definition for preventive maintenance schedules.
/// </summary>
public sealed class RuntimeRecurrenceRule
{
    public const int MaxAllowedOccurrencesPerBatch = 20;

    public EquipmentMeterUnit MeterUnit { get; private set; }
    public decimal ThresholdInterval { get; private set; }
    public decimal StartingBaselineReading { get; private set; }
    public int MaxOccurrencesPerBatch { get; private set; } = MaxAllowedOccurrencesPerBatch;

    public RuntimeRecurrenceRule()
    {
    }

    private RuntimeRecurrenceRule(
        EquipmentMeterUnit meterUnit,
        decimal thresholdInterval,
        decimal startingBaselineReading,
        int maxOccurrencesPerBatch)
    {
        MeterUnit = meterUnit;
        ThresholdInterval = thresholdInterval;
        StartingBaselineReading = startingBaselineReading;
        MaxOccurrencesPerBatch = maxOccurrencesPerBatch;
    }

    public static RuntimeRecurrenceRule Create(
        EquipmentMeterUnit meterUnit,
        decimal thresholdInterval,
        decimal startingBaselineReading = 0m,
        int maxOccurrencesPerBatch = MaxAllowedOccurrencesPerBatch)
    {
        if (!Enum.IsDefined(meterUnit))
            throw new ArgumentOutOfRangeException(nameof(meterUnit), "Invalid equipment meter unit.");

        if (thresholdInterval <= 0m)
            throw new ArgumentOutOfRangeException(nameof(thresholdInterval), "ThresholdInterval must be greater than zero.");

        if (startingBaselineReading < 0m)
            throw new ArgumentOutOfRangeException(nameof(startingBaselineReading), "StartingBaselineReading cannot be negative.");

        if (maxOccurrencesPerBatch < 1 || maxOccurrencesPerBatch > MaxAllowedOccurrencesPerBatch)
            throw new ArgumentOutOfRangeException(nameof(maxOccurrencesPerBatch), $"MaxOccurrencesPerBatch must be between 1 and {MaxAllowedOccurrencesPerBatch}.");

        return new RuntimeRecurrenceRule(
            meterUnit,
            decimal.Round(thresholdInterval, 4, MidpointRounding.AwayFromZero),
            decimal.Round(startingBaselineReading, 4, MidpointRounding.AwayFromZero),
            maxOccurrencesPerBatch);
    }
}
