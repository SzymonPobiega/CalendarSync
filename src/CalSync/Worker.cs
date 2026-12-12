using CalSync.Engine;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalSync;

public sealed class Worker(SyncEngine engine, IOptions<CalSyncOptions> options, ILogger<Worker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.PollIntervalMinutes));
        log.LogInformation("CalSync started: every {Interval}, window {Days} days{DryRun}", interval, options.Value.WindowDays,
            options.Value.DryRun ? ", DRY RUN (nothing is written)" : "");

        using var timer = new PeriodicTimer(interval);
        do
        {
            try { await engine.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Sync run failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
