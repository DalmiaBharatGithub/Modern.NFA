using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Scheduler;

/// <summary>One server-side task a job can run. Run resolves the services it needs from the job's scope and returns the result text.</summary>
/// <param name="Steps">Step titles shown on the Scheduler screen; the services report them with <see cref="JobProgress"/>.</param>
/// <param name="Default">Schedule of the built-in job of this task: active and minutes, from the configuration.</param>
public sealed record SchedulerTaskInfo(string Key, string Title, string Description, IReadOnlyList<string> Steps,
    Func<IServiceProvider, (bool Active, int Minutes)> Default, Func<IServiceProvider, CancellationToken, Task<string>> Run);

/// <summary>
/// The tasks of the application. Each one has a built-in job on the Scheduler screen, and can be part of an own job. Everything runs
/// inside the API (no Windows Task Scheduler, no stored credentials). Add a task by appending to All.
/// </summary>
public static class SchedulerTasks
{
    public const string NothingToSend = "No mail is waiting.";
    public const string ReadHr4u = "Read employees from HR4U", SaveMirror = "Save employee_master", UpdateUsers = "Update NFA users", WriteErrors = "Write error file", ReadDiscrepancies = "Read discrepancies", SendReport = "Send report",
        ReadMails = "Read waiting mails", SendMails = "Send mails", FindSeparating = "Find separating approvers", FindStuck = "Find NFAs with an inactive approver", QueueMails = "Queue alert mails",
        CleanSessions = "Remove expired sign-in sessions", CleanHistory = "Remove old run history";

    public static readonly IReadOnlyList<SchedulerTaskInfo> All =
    [
        new("EMPLOYEE_SYNC", "HR4U Employee Sync", "Copies new and changed employees from HR4U and updates the NFA users.", [ReadHr4u, SaveMirror, UpdateUsers, WriteErrors],
            sp => Opt<EmployeeMasterOptions>(sp) is var o ? (o.SyncEnabled, Math.Max(o.SyncIntervalMinutes, 5)) : default,
            async (sp, ct) =>
            {
                var r = await sp.GetRequiredService<IEmployeeSyncService>().SyncAsync(ct);
                return $"Pulled {r.Pulled}, inserted {r.Inserted}, updated {r.Updated} in {r.Duration.TotalSeconds:0.0}s." +
                    (r.Users is { } u ? $" NFA users: {u.Created} created, {u.Updated} updated, {u.NotSaved} not saved, {u.Issues} problem(s){(u.IssueFile is null ? "" : $" in {u.IssueFile}")}." : "");
            }),

        new("HR4U_REPORT", "HR4U Discrepancy Report", "Sends the problems of the last HR4U synchronisation as an Excel file: per operating unit to the users with Rule 12 (Unit MDM), all units to the users with Rule 13 (Universal MDM).", [ReadDiscrepancies, SendReport],
            _ => (false, 1440),
            async (sp, ct) => await sp.GetRequiredService<IHr4uDiscrepancyService>().SendAsync(ct)),

        new("MAIL_DISPATCH", "Mail Dispatch", "Sends the waiting mails of NFA_COMMUNICATION by SMTP. Enable it only when no other job (old application, SQL Agent) sends them, otherwise mails go out twice.", [ReadMails, SendMails],
            sp => Opt<NotificationOptions>(sp) is var o ? (o.Enabled && o.DispatchEnabled, 1) : default,
            async (sp, ct) => await sp.GetRequiredService<MailDispatcher>().DispatchAsync(ct)),

        new("SEPARATION_ALERTS", "Separation Alerts", "Informs about approvers who leave within 7 days while NFAs are pending with them.", [FindSeparating, QueueMails],
            sp => (Opt<NotificationOptions>(sp).Enabled, 1440),
            async (sp, ct) => $"{await sp.GetRequiredService<ISeparationService>().NotifyAsync(ct)} separation alert mail(s) queued."),

        new("STUCK_NFA_ALERTS", "Stuck-NFA Alerts", "Informs MDM about NFAs that are pending with an inactive approver.", [FindStuck, QueueMails],
            sp => (Opt<NotificationOptions>(sp).Enabled, 1440),
            async (sp, ct) => $"{await sp.GetRequiredService<ISeparationService>().NotifyStuckByInactiveApproverAsync(ct)} stuck-NFA alert mail(s) queued."),

        new("CLEAN_UP", "Clean-up", "Removes sign-in sessions that expired more than 30 days ago and run history older than 90 days. NFA data and logs are not touched.", [CleanSessions, CleanHistory],
            _ => (false, 1440),
            async (sp, ct) =>
            {
                var db = sp.GetRequiredService<IDbExecutor>();
                JobProgress.Step(CleanSessions);
                var sessions = await db.ExecuteAsync(JobEndpoints.OldSessionsSql, ct: ct);
                JobProgress.Step(CleanHistory);
                var runs = await db.ExecuteAsync(JobEndpoints.OldRunsSql, ct: ct);
                return $"{sessions} expired session(s) and {runs} old run(s) removed.";
            }),
    ];

    private static T Opt<T>(IServiceProvider sp) where T : class => sp.GetRequiredService<IOptions<T>>().Value;

    public static SchedulerTaskInfo? Find(string key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
}
