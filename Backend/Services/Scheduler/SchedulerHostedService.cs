using Microsoft.Extensions.DependencyInjection;
using NFA.Api.Interfaces;

namespace NFA.Api.Services.Scheduler;

/// <summary>
/// Background worker that runs due scheduled jobs. Ticks once a minute, resolves ISchedulerService in a fresh
/// scope, and lets it run every active job whose next run is due. Runs entirely inside the API.
/// </summary>
public sealed class SchedulerHostedService(IServiceScopeFactory scopes, ILogger<SchedulerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ISchedulerService>().RunDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Scheduler tick failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
