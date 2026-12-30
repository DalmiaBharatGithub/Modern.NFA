using System.Diagnostics;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>
/// HR4U MySQL employee_master -> MSSQL copy (EmployeeMaster:MirrorTable).
/// Pulls rows with updated_on &gt; CURRENT_DATE - LookbackDays, plus every employee code not yet present in the MSSQL copy;
/// with the first run after a start and once in FullReadHours all rows.
/// Only active employees with a dalmiabharat / dalmiacement e-mail address are added (<see cref="EmployeeEligibility"/>).
/// Then NFA_USER_MASTER is updated from the copy (<see cref="EmployeeUserSyncService"/>).
/// </summary>
public sealed class EmployeeSyncService(
    IEmployeeMasterSource source, IEmployeeMirrorStore mirror, IEmployeeUserSyncService users, IOptions<EmployeeMasterOptions> options,
    ILogger<EmployeeSyncService> logger) : IEmployeeSyncService
{
    // One full sync at a time per process.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastFullRead = DateTime.MinValue;

    public async Task<EmployeeSyncResult> SyncAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var sw = Stopwatch.StartNew();
            JobProgress.Step(SchedulerTasks.ReadHr4u);
            var full = options.Value.FullReadHours > 0 && DateTime.UtcNow - _lastFullRead >= TimeSpan.FromHours(options.Value.FullReadHours);
            var changed = full ? await source.GetAllAsync(ct) : await source.GetChangedAsync(options.Value.LookbackDays, ct);

            var present = await mirror.GetCodesAsync(ct);
            var pulled = changed.Select(r => r.EmployeeCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = (await source.GetAllCodesAsync(ct))
                .Where(c => !present.Contains(c) && !pulled.Contains(c))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var added = missing.Count > 0 ? await source.GetByCodesAsync(missing, ct) : [];

            // Requirement 7.1: only active employees with an allowed e-mail domain enter the MSSQL copy. An employee who is already
            // there and has become inactive is still updated – otherwise the copy would keep showing a leaver as active.
            var all = changed.Concat(added).ToList();
            EmployeeEligibility.WarnWhenStatusUnknown(all, options.Value, logger);
            var eligible = all.Where(r => EmployeeEligibility.IsEligible(r, options.Value, DateTime.Today)).ToList();
            var leavers = all.Except(eligible).Where(r => present.Contains(r.EmployeeCode)).ToList();
            JobProgress.Step(SchedulerTasks.SaveMirror, $"{eligible.Count} employee(s)");
            var (inserted, updated) = await mirror.UpsertAsync(eligible.Concat(leavers).ToList(), ct);
            if (full) _lastFullRead = DateTime.UtcNow;
            // Not copied and not a leaver: the employee would be missing in NFA without anyone knowing why.
            var leftOut = all.Except(eligible).Except(leavers).Where(r => EmployeeEligibility.HasAllowedDomain(r.Email, options.Value))
                .Select(r => (Employee: r, Reason: EmployeeEligibility.WhyInactive(r, options.Value, DateTime.Today) ?? string.Empty)).Where(x => x.Reason.StartsWith(EmployeeEligibility.NoStatus, StringComparison.Ordinal)).ToList();
            var result = new EmployeeSyncResult(eligible.Count, inserted, updated, sw.Elapsed, all.Count - eligible.Count);
            logger.LogInformation("HR4U sync: pulled {Pulled} (changed {Changed}, missing {Missing}), left out {Excluded} inactive / other domain ({Leavers} already copied were updated), inserted {Inserted}, updated {Updated} in {Ms} ms",
                all.Count, changed.Count, added.Count, result.Excluded, leavers.Count, inserted, updated, (long)sw.Elapsed.TotalMilliseconds);
            return options.Value.UpdateUserMaster ? result with { Users = await users.RunAsync(ct, leftOut), Duration = sw.Elapsed } : result;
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
