using LostSales.Core.Detection;
using LostSales.Infrastructure.Data;
using LostSales.Infrastructure.Reporting;

namespace LostSales.Worker;

public sealed class WorkerOptions
{
    /// <summary>Local time of the nightly run (after POS / ERP end-of-day transfers have landed).</summary>
    public TimeOnly RunAt { get; init; } = new(2, 0);

    /// <summary>Run once immediately and exit (CI, demos, manual backfills).</summary>
    public bool RunOnce { get; init; }

    /// <summary>After the nightly run on this day, the weekly executive report is written as PDF.</summary>
    public DayOfWeek WeeklyReportDay { get; init; } = DayOfWeek.Monday;

    /// <summary>Folder for generated reports (relative paths resolve against the working directory).</summary>
    public string ReportDirectory { get; init; } = "reports";
}

/// <summary>
/// Nightly lost sales detection, plus the weekly executive report on <see cref="WorkerOptions.WeeklyReportDay"/>.
/// Runs can also be triggered on demand through the API.
/// </summary>
public sealed class NightlyDetectionWorker(
    DetectionService detection, WeeklyReportQueries reports, WorkerOptions options,
    IHostApplicationLifetime lifetime, ILogger<NightlyDetectionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.RunOnce)
        {
            await RunSafelyAsync(stoppingToken);
            await WriteWeeklyReportAsync(stoppingToken);
            lifetime.StopApplication();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = UntilNextRun(DateTime.Now, options.RunAt);
            logger.LogInformation("Next detection run in {Delay:hh\\:mm}", delay);
            await Task.Delay(delay, stoppingToken);
            await RunSafelyAsync(stoppingToken);
            if (DateTime.Now.DayOfWeek == options.WeeklyReportDay)
                await WriteWeeklyReportAsync(stoppingToken);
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

    private async Task WriteWeeklyReportAsync(CancellationToken ct)
    {
        try
        {
            var report = await reports.BuildAsync(UserContext.System, "Genel Merkez · tüm mağazalar", ct);
            if (report is null) return;

            Directory.CreateDirectory(options.ReportDirectory);
            var path = Path.Combine(options.ReportDirectory, $"kacan-ciro-haftalik-{report.WeekEnd:yyyy-MM-dd}.pdf");
            await File.WriteAllBytesAsync(path, WeeklyReportDocument.Render(report), ct);
            logger.LogInformation("Weekly report written to {Path}", Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Weekly report failed");
        }
    }

    public static TimeSpan UntilNextRun(DateTime now, TimeOnly runAt)
    {
        var next = now.Date + runAt.ToTimeSpan();
        if (next <= now) next = next.AddDays(1);
        return next - now;
    }
}
