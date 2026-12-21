using Microsoft.Extensions.DependencyInjection;
using NFA.Api.Interfaces;

namespace NFA.Api.Services.Scheduler;

/// <summary>One server-side task a scheduled job can run. Run resolves the services it needs from the job's scope.</summary>
public sealed record SchedulerTaskInfo(string Key, string Title, string Description,
    Func<IServiceProvider, CancellationToken, Task<string>> Run);

/// <summary>
/// The catalogue of tasks a scheduled job can chain. These wrap existing server-side operations, so a job runs
/// entirely inside the API (no Windows Task Scheduler, no stored credentials). Add a task by appending to All.
/// </summary>
public static class SchedulerTasks
{
    public static readonly IReadOnlyList<SchedulerTaskInfo> All = new SchedulerTaskInfo[]
    {
        new("EMPLOYEE_SYNC", "Employee Master Sync",
            "Pull the latest employees from HR4U into NFA_USER_MASTER.",
            async (sp, ct) =>
            {
                var r = await sp.GetRequiredService<IEmployeeSyncService>().SyncAsync(ct);
                return $"Pulled {r.Pulled}, inserted {r.Inserted}, updated {r.Updated} in {r.Duration.TotalSeconds:0.0}s.";
            }),

        new("SEPARATION_ALERTS", "Separation Alerts",
            "Notify about approvers who are separating while documents are pending with them.",
            async (sp, ct) =>
            {
                var n = await sp.GetRequiredService<ISeparationService>().NotifyAsync(ct);
                return $"{n} separation alert mail(s) queued.";
            }),

        new("STUCK_NFA_ALERTS", "Stuck-NFA Alerts",
            "Notify when NFAs are stuck with an inactive approver (MDM separation alert).",
            async (sp, ct) =>
            {
                var n = await sp.GetRequiredService<ISeparationService>().NotifyStuckByInactiveApproverAsync(ct);
                return $"{n} stuck-NFA alert mail(s) queued.";
            }),
    };

    public static SchedulerTaskInfo? Find(string key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
}
