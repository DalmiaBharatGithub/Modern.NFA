using System.Diagnostics;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// HR4U MySQL employee_master -> MSSQL copy (EmployeeMaster:MirrorTable).
/// Pulls rows with updated_on &gt; CURRENT_DATE - LookbackDays, plus every employee code not yet present in the MSSQL copy.
/// </summary>
public sealed class EmployeeSyncService(
    IEmployeeMasterSource source, IEmployeeMirrorStore mirror, IOptions<EmployeeMasterOptions> options,
    ILogger<EmployeeSyncService> logger) : IEmployeeSyncService
{
    // One full sync at a time per process.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<EmployeeSyncResult> SyncAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var sw = Stopwatch.StartNew();
            var changed = await source.GetChangedAsync(options.Value.LookbackDays, ct);

            var present = await mirror.GetCodesAsync(ct);
            var pulled = changed.Select(r => r.EmployeeCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = (await source.GetAllCodesAsync(ct))
                .Where(c => !present.Contains(c) && !pulled.Contains(c))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var added = missing.Count > 0 ? await source.GetByCodesAsync(missing, ct) : [];

            var rows = changed.Concat(added).ToList();
            var (inserted, updated) = await mirror.UpsertAsync(rows, ct);
            var result = new EmployeeSyncResult(rows.Count, inserted, updated, sw.Elapsed);
            logger.LogInformation("HR4U sync: pulled {Pulled} (changed {Changed}, missing {Missing}), inserted {Inserted}, updated {Updated} in {Ms} ms",
                rows.Count, changed.Count, added.Count, inserted, updated, (long)sw.Elapsed.TotalMilliseconds);
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<EmployeeMasterRecord?> SyncByEmailAsync(string email, CancellationToken ct)
    {
        var rec = await source.FindByEmailAsync(email, ct);
        if (rec is null) return null;
        await mirror.UpsertAsync([rec], ct);
        return rec;
    }
}

/// <summary>Runs <see cref="IEmployeeSyncService.SyncAsync"/> shortly after start-up and then every SyncIntervalMinutes.</summary>
public sealed class EmployeeSyncHostedService(
    IServiceScopeFactory scopes, IOptions<EmployeeMasterOptions> options, ILogger<EmployeeSyncHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.SyncEnabled)
        {
            logger.LogInformation("HR4U sync is disabled (EmployeeMaster:SyncEnabled = false)");
            return;
        }

        try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(o.StartupDelaySeconds, 0)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IEmployeeSyncService>().SyncAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "HR4U sync failed – will retry at the next interval");
            }

            try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(o.SyncIntervalMinutes, 5)), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
