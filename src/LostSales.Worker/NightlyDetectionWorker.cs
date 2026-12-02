using LostSales.Core.Detection;

namespace LostSales.Worker;

public sealed class WorkerOptions
{
    /// <summary>Local time of the nightly run (after POS / ERP end-of-day transfers have landed).</summary>
    public TimeOnly RunAt { get; init; } = new(2, 0);

    /// <summary>Run once immediately and exit (CI, demos, manual backfills).</summary>
    public bool RunOnce { get; init; }
}

/// <summary>Nightly lost sales detection. n8n can also trigger runs on demand through the API.</summary>
public sealed class NightlyDetectionWorker(
    DetectionService detection, WorkerOptions options, IHostApplicationLifetime lifetime, ILogger<NightlyDetectionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.RunOnce)
        {
            await RunSafelyAsync(stoppingToken);
            lifetime.StopApplication();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = UntilNextRun(DateTime.Now, options.RunAt);
            logger.LogInformation("Next detection run in {Delay:hh\\:mm}", delay);
            await Task.Delay(delay, stoppingToken);
            await RunSafelyAsync(stoppingToken);
        }
    }

    private async Task RunSafelyAsync(CancellationToken ct)
    {
        try
        {
            await detection.RunAsync("Worker", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Already logged and recorded on the run; keep the worker alive for tomorrow
            logger.LogError(ex, "Nightly detection failed");
        }
    }

    public static TimeSpan UntilNextRun(DateTime now, TimeOnly runAt)
    {
        var next = now.Date + runAt.ToTimeSpan();
        if (next <= now) next = next.AddDays(1);
        return next - now;
    }
}
