namespace MaintenX.Worker;

using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.Notifications.Services;

public sealed class Worker : BackgroundService
{
    private readonly IPreventiveMaintenancePollingDispatcher _dispatcher;
    private readonly INotificationOutboxDispatcher? _notificationDispatcher;
    private readonly PreventiveMaintenancePollingOptions _options;
    private readonly ILogger<Worker> _logger;

    public Worker(
        IPreventiveMaintenancePollingDispatcher dispatcher,
        PreventiveMaintenancePollingOptions options,
        ILogger<Worker> logger,
        INotificationOutboxDispatcher? notificationDispatcher = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _notificationDispatcher = notificationDispatcher;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MaintenX Preventive Maintenance Worker initialized (interval={IntervalSeconds}s, batchSize={BatchSize}).",
            _options.PollIntervalSeconds, _options.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = await _dispatcher.PollAndDispatchOnceAsync(stoppingToken);
                if (result.DiscoveredSchedules > 0 || result.GeneratedWorkOrders > 0 || result.FailedSchedules > 0)
                {
                    _logger.LogInformation(
                        "PM polling cycle complete: discovered={Discovered}, processed={Processed}, generated={Generated}, skippedLock={SkippedLock}, failed={Failed}.",
                        result.DiscoveredSchedules, result.ProcessedSchedules, result.GeneratedWorkOrders, result.SkippedDueToLock, result.FailedSchedules);
                }

                if (_notificationDispatcher is not null)
                {
                    var notifResult = await _notificationDispatcher.PollAndDispatchOnceAsync(stoppingToken);
                    if (notifResult.ClaimedCount > 0)
                    {
                        _logger.LogInformation(
                            "Notification outbox cycle complete: claimed={Claimed}, dispatched={Dispatched}, failed={Failed}, deadLettered={DeadLettered}.",
                            notifResult.ClaimedCount, notifResult.DispatchedCount, notifResult.FailedCount, notifResult.DeadLetteredCount);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception during PM polling cycle.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds)), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("MaintenX Preventive Maintenance Worker stopped.");
    }
}
