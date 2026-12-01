using Microsoft.Extensions.Options;

namespace EPM_Dashboard.Server.Services;

/// <summary>Runs the EPM-to-SQL sync at startup and then every Sync:IntervalMinutes.</summary>
public sealed class JobSyncWorker(
    JobSyncService sync,
    IOptions<SyncOptions> options,
    ILogger<JobSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;

        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.IntervalMinutes));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await sync.SyncTodayAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "EPM sync failed; will retry in {Interval}", interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
