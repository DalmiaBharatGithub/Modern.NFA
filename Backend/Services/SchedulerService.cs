using System.Diagnostics;
using System.Text;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>In-app scheduler. See <see cref="ISchedulerService"/>. Jobs chain built-in tasks (SchedulerTasks) on a repeat interval.</summary>
public sealed class SchedulerService(IDbExecutor db, IServiceProvider sp, ILogger<SchedulerService> logger) : ISchedulerService
{
    public IReadOnlyList<ScheduledTaskDto> Tasks() =>
        SchedulerTasks.All.Select(t => new ScheduledTaskDto(t.Key, t.Title, t.Description)).ToList();

    public async Task<IReadOnlyList<ScheduledJobDto>> JobsAsync(CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT NSJ_ID, NSJ_NAME, NSJ_DESC, NSJ_STEPS, NSJ_INTERVAL_MINUTES, NSJ_ACTIVE, " +
            "CONVERT(varchar(19), NSJ_LAST_RUN, 120) LAST_RUN, CONVERT(varchar(19), NSJ_NEXT_RUN, 120) NEXT_RUN, NSJ_LAST_STATUS " +
            "FROM NFA_SCHEDULED_JOBS ORDER BY NSJ_NAME", Map, ct: ct);

    private static ScheduledJobDto Map(System.Data.Common.DbDataReader r) => new(
        r.Long("NSJ_ID"), r.Str("NSJ_NAME"), r.StrOrNull("NSJ_DESC"),
        SplitSteps(r.Str("NSJ_STEPS")), r.Int("NSJ_INTERVAL_MINUTES"), r.Int("NSJ_ACTIVE") == 1,
        r.StrOrNull("LAST_RUN"), r.StrOrNull("NEXT_RUN"), r.StrOrNull("NSJ_LAST_STATUS"));

    private static List<string> SplitSteps(string s) =>
        (s ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public async Task<ScheduledJobDto> SaveAsync(CurrentUser by, long? id, ScheduledJobRequest req, CancellationToken ct)
    {
        var name = (req.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new BadRequestException("Please enter a job name.");
        var steps = (req.Steps ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (steps.Count == 0) throw new BadRequestException("Please add at least one task to the job.");
        var unknown = steps.FirstOrDefault(s => SchedulerTasks.Find(s) is null);
        if (unknown is not null) throw new BadRequestException($"Unknown task: {unknown}.");
        var interval = Math.Max(1, req.IntervalMinutes);
        var stepsCsv = string.Join(',', steps);
        var active = req.Active ? 1 : 2;

        if (id is > 0)
        {
            var n = await db.ExecuteAsync(
                "UPDATE NFA_SCHEDULED_JOBS SET NSJ_NAME=@Name, NSJ_DESC=@Desc, NSJ_STEPS=@Steps, NSJ_INTERVAL_MINUTES=@Int, NSJ_ACTIVE=@Active, " +
                "NSJ_NEXT_RUN=DATEADD(MINUTE,@Int,GETDATE()), NSJ_MD_DATE=GETDATE(), NSJ_MD_USER=@By WHERE NSJ_ID=@Id",
                new { Name = name, Desc = req.Description, Steps = stepsCsv, Int = interval, Active = active, By = by.UserName, Id = id.Value }, ct: ct);
            if (n == 0) throw new NotFoundException("Scheduled job not found.");
            return (await JobsAsync(ct)).First(j => j.Id == id.Value);
        }

        var newId = Convert.ToInt64(await db.ExecuteScalarAsync(
            "INSERT INTO NFA_SCHEDULED_JOBS (NSJ_NAME, NSJ_DESC, NSJ_STEPS, NSJ_INTERVAL_MINUTES, NSJ_ACTIVE, NSJ_NEXT_RUN, NSJ_CR_USER) " +
            "VALUES (@Name, @Desc, @Steps, @Int, @Active, DATEADD(MINUTE,@Int,GETDATE()), @By); SELECT CAST(SCOPE_IDENTITY() AS BIGINT)",
            new { Name = name, Desc = req.Description, Steps = stepsCsv, Int = interval, Active = active, By = by.UserName }, ct: ct));
        return (await JobsAsync(ct)).First(j => j.Id == newId);
    }

    public async Task SetActiveAsync(CurrentUser by, long id, bool active, CancellationToken ct)
    {
        var n = await db.ExecuteAsync(
            "UPDATE NFA_SCHEDULED_JOBS SET NSJ_ACTIVE=@A, NSJ_MD_DATE=GETDATE(), NSJ_MD_USER=@By, " +
            "NSJ_NEXT_RUN = CASE WHEN @A=1 THEN DATEADD(MINUTE, NSJ_INTERVAL_MINUTES, GETDATE()) ELSE NSJ_NEXT_RUN END WHERE NSJ_ID=@Id",
            new { A = active ? 1 : 2, By = by.UserName, Id = id }, ct: ct);
        if (n == 0) throw new NotFoundException("Scheduled job not found.");
    }

    public async Task DeleteAsync(CurrentUser by, long id, CancellationToken ct)
    {
        await db.ExecuteAsync("DELETE FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_JOB_ID=@Id", new { Id = id }, ct: ct);
        var n = await db.ExecuteAsync("DELETE FROM NFA_SCHEDULED_JOBS WHERE NSJ_ID=@Id", new { Id = id }, ct: ct);
        if (n == 0) throw new NotFoundException("Scheduled job not found.");
    }

    public async Task<IReadOnlyList<ScheduledJobLogDto>> LogsAsync(long jobId, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT TOP (100) NSL_ID, NSL_JOB_ID, CONVERT(varchar(19), NSL_RUN_AT, 120) RUN_AT, NSL_STATUS, NSL_DETAIL, ISNULL(NSL_DURATION_MS,0) NSL_DURATION_MS " +
            "FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_JOB_ID=@Id ORDER BY NSL_ID DESC",
            r => new ScheduledJobLogDto(r.Long("NSL_ID"), r.Long("NSL_JOB_ID"), r.Str("RUN_AT"), r.Str("NSL_STATUS"),
                r.StrOrNull("NSL_DETAIL"), r.Int("NSL_DURATION_MS")),
            new { Id = jobId }, ct: ct);

    public async Task<string> RunNowAsync(long id, CancellationToken ct)
    {
        var job = (await db.QueryAsync(
            "SELECT NSJ_ID, NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES FROM NFA_SCHEDULED_JOBS WHERE NSJ_ID=@Id",
            r => (Id: r.Long("NSJ_ID"), Name: r.Str("NSJ_NAME"), Steps: SplitSteps(r.Str("NSJ_STEPS")), Interval: r.Int("NSJ_INTERVAL_MINUTES")),
            new { Id = id }, ct: ct)).FirstOrDefault();
        if (job.Id == 0) throw new NotFoundException("Scheduled job not found.");
        return await ExecuteJobAsync(job.Id, job.Name, job.Steps, job.Interval, ct);
    }

    public async Task RunDueAsync(CancellationToken ct)
    {
        var due = await db.QueryAsync(
            "SELECT NSJ_ID, NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES FROM NFA_SCHEDULED_JOBS " +
            "WHERE NSJ_ACTIVE=1 AND (NSJ_NEXT_RUN IS NULL OR NSJ_NEXT_RUN <= GETDATE())",
            r => (Id: r.Long("NSJ_ID"), Name: r.Str("NSJ_NAME"), Steps: SplitSteps(r.Str("NSJ_STEPS")), Interval: r.Int("NSJ_INTERVAL_MINUTES")), ct: ct);
        foreach (var job in due)
        {
            if (ct.IsCancellationRequested) break;
            try { await ExecuteJobAsync(job.Id, job.Name, job.Steps, job.Interval, ct); }
            catch (Exception ex) { logger.LogError(ex, "Scheduled job {Id} failed", job.Id); }
        }
    }

    private async Task<string> ExecuteJobAsync(long id, string name, List<string> steps, int interval, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var sb = new StringBuilder();
        var ok = true;
        foreach (var key in steps)
        {
            var task = SchedulerTasks.Find(key);
            if (task is null) { ok = false; sb.AppendLine($"[{key}] skipped — unknown task."); continue; }
            try { var msg = await task.Run(sp, ct); sb.AppendLine($"[{task.Title}] {msg}"); }
            catch (Exception ex) { ok = false; sb.AppendLine($"[{task.Title}] FAILED — {ex.Message}"); logger.LogError(ex, "Task {Key} in job {Id} failed", key, id); }
        }
        sw.Stop();
        var status = ok ? "Success" : "Failed";
        var detail = sb.ToString().Trim();
        await db.ExecuteAsync(
            "INSERT INTO NFA_SCHEDULED_JOB_LOG (NSL_JOB_ID, NSL_STATUS, NSL_DETAIL, NSL_DURATION_MS) VALUES (@Id, @St, @Detail, @Ms)",
            new { Id = id, St = status, Detail = detail, Ms = (int)sw.ElapsedMilliseconds }, ct: ct);
        await db.ExecuteAsync(
            "UPDATE NFA_SCHEDULED_JOBS SET NSJ_LAST_RUN=GETDATE(), NSJ_LAST_STATUS=@St, NSJ_NEXT_RUN=DATEADD(MINUTE,@Int,GETDATE()) WHERE NSJ_ID=@Id",
            new { St = status, Int = Math.Max(1, interval), Id = id }, ct: ct);
        logger.LogInformation("Scheduled job {Name} ({Id}) ran: {Status}", name, id, status);
        return detail.Length > 0 ? detail : $"{status} (no output).";
    }
}
