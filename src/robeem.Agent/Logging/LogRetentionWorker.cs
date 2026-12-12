namespace robeem.Agent.Logging;

/// <summary>Deletes the log files older than ten days when the agent starts and then every few hours, so that a service that runs for months keeps ten days.</summary>
public sealed class LogRetentionWorker : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly string _dataFolder;
    private readonly TimeProvider _clock;
    private readonly ILogger<LogRetentionWorker> _logger;

    public LogRetentionWorker(LogSettings settings, TimeProvider clock, ILogger<LogRetentionWorker> logger)
    {
        _dataFolder = settings.DataFolder;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Purges now. Public so a test can drive it without the timer.</summary>
    public int PurgeNow()
    {
        var deleted = LogFiles.Purge(_dataFolder, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
        if (deleted > 0)
        {
            _logger.LogInformation("Deleted {Count} log files older than {Days} days.", deleted, LogFiles.KeepDays);
        }

        return deleted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            PurgeNow();
            try
            {
                await Task.Delay(Every, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
