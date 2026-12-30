using System.Diagnostics;
using System.Text;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>
/// In-app scheduler (NFA_SCHEDULED_JOBS, NFA_SCHEDULED_JOB_LOG). Every task of <see cref="SchedulerTasks"/> has a built-in job, which is added here
/// when it is missing (NSJ_CR_USER = 'BUILT-IN'); further jobs chain tasks. A job runs in the background and reports its steps to <see cref="JobRunTracker"/>.
/// </summary>
public sealed class SchedulerService(IDbExecutor db, IServiceProvider sp, IServiceScopeFactory scopes, JobRunTracker tracker, IHostApplicationLifetime lifetime,
    ILogger<SchedulerService> logger) : ISchedulerService
{
    private const int MinInterval = 5, MaxInterval = 43200; // 5 minutes to 30 days; built-in jobs from 1 minute
    private const string BuiltIn = "BUILT-IN";
    private const string TablesMissing = "The scheduler tables do not exist yet. Please run the database script 'NFA DB Change SQL6.sql' and try again.";

    private sealed record Job(long Id, string Name, List<string> Steps, int Interval);

    public IReadOnlyList<ScheduledTaskDto> Tasks() =>
        SchedulerTasks.All.Select(t => new ScheduledTaskDto(t.Key, t.Title, t.Description)).ToList();

    public JobRunDto? Progress(long id) => tracker.Get(id)?.View();

    private async Task<bool> TablesExistAsync(CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT CASE WHEN OBJECT_ID('dbo.NFA_SCHEDULED_JOBS') IS NULL OR OBJECT_ID('dbo.NFA_SCHEDULED_JOB_LOG') IS NULL THEN 0 ELSE 1 END", ct: ct) ?? 0) == 1;

    /// <summary>Adds the built-in jobs that are missing, with the schedule of the configuration. Later changes on the screen are kept.</summary>
    private async Task AddBuiltInAsync(CancellationToken ct)
    {
        foreach (var t in SchedulerTasks.All)
        {
            var (active, minutes) = t.Default(sp);
            await db.ExecuteAsync(
                "INSERT INTO NFA_SCHEDULED_JOBS (NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES, NSJ_ACTIVE, NSJ_CR_USER) SELECT @Name, @Key, @Int, @Active, 'BUILT-IN' " +
                "WHERE NOT EXISTS (SELECT 1 FROM NFA_SCHEDULED_JOBS WHERE NSJ_CR_USER = 'BUILT-IN' AND NSJ_STEPS = @Key)",
                new { Name = t.Title, t.Key, Int = minutes, Active = active ? 1 : 2 }, ct: ct);
        }
    }

    public async Task<IReadOnlyList<ScheduledJobDto>> JobsAsync(CancellationToken ct)
    {
        if (!await TablesExistAsync(ct)) throw new BusinessRuleException(TablesMissing);
        await AddBuiltInAsync(ct);
        return await db.QueryAsync(
            "SELECT NSJ_CR_USER, NSJ_ID, NSJ_NAME, NSJ_DESC, NSJ_STEPS, NSJ_INTERVAL_MINUTES, NSJ_ACTIVE, " +
            "CONVERT(varchar(19), NSJ_LAST_RUN, 120) LAST_RUN, CONVERT(varchar(19), NSJ_NEXT_RUN, 120) NEXT_RUN, NSJ_LAST_STATUS, " +
            "(SELECT TOP (1) NSL_DETAIL FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_JOB_ID = NSJ_ID ORDER BY NSL_ID DESC) LAST_DETAIL " +
            "FROM NFA_SCHEDULED_JOBS ORDER BY CASE WHEN NSJ_CR_USER = 'BUILT-IN' THEN 0 ELSE 1 END, NSJ_ID", Map, ct: ct);
    }

    private ScheduledJobDto Map(System.Data.Common.DbDataReader r) => new(
        r.Long("NSJ_ID"), r.Str("NSJ_NAME"), r.Str("NSJ_CR_USER") == BuiltIn ? SchedulerTasks.Find(r.Str("NSJ_STEPS"))?.Description : r.StrOrNull("NSJ_DESC"),
        SplitSteps(r.Str("NSJ_STEPS")), r.Int("NSJ_INTERVAL_MINUTES"), r.Int("NSJ_ACTIVE") == 1,
        r.StrOrNull("LAST_RUN"), r.StrOrNull("NEXT_RUN"), r.StrOrNull("NSJ_LAST_STATUS"),
        r.Str("NSJ_CR_USER") == BuiltIn, tracker.Get(r.Long("NSJ_ID"))?.IsRunning == true, ExistingFiles(r.Str("LAST_DETAIL")));

    /// <summary>Error files named in the result of a run. Only files that still exist are offered.</summary>
    private List<string> ExistingFiles(string detail) => sp.GetService<JobErrorFiles>() is { } files ? JobErrorFiles.NamesIn(detail).Where(files.Exists).ToList() : [];

    private static List<string> SplitSteps(string s) =>
        (s ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public async Task<ScheduledJobDto> SaveAsync(CurrentUser by, long? id, ScheduledJobRequest req, CancellationToken ct)
    {
        if (id is > 0 && (await JobsAsync(ct)).FirstOrDefault(j => j.Id == id) is { BuiltIn: true } fixedJob)
        {
            // Only the schedule of a built-in job can be changed.
            if (req.IntervalMinutes is < 1 or > MaxInterval) throw new BadRequestException($"Run every must be between 1 and {MaxInterval} minutes.");
            await db.ExecuteAsync(
                "UPDATE NFA_SCHEDULED_JOBS SET NSJ_INTERVAL_MINUTES=@Int, NSJ_ACTIVE=@Active, NSJ_NEXT_RUN=DATEADD(MINUTE,@Int,GETDATE()), NSJ_MD_DATE=GETDATE(), NSJ_MD_USER=@By WHERE NSJ_ID=@Id",
                new { Int = req.IntervalMinutes, Active = req.Active ? 1 : 2, By = by.UserName, Id = fixedJob.Id }, ct: ct);
            logger.LogInformation("Built-in job {Name}: every {Minutes} minutes, active {Active}, by {By}", fixedJob.Name, req.IntervalMinutes, req.Active, by.UserId);
            return (await JobsAsync(ct)).First(j => j.Id == fixedJob.Id);
        }
        var name = (req.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new BadRequestException("Please enter a job name.");
        var steps = (req.Steps ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (steps.Count == 0) throw new BadRequestException("Please add at least one task to the job.");
        var unknown = steps.FirstOrDefault(s => SchedulerTasks.Find(s) is null);
        if (unknown is not null) throw new BadRequestException($"Unknown task: {unknown}.");
        if (req.IntervalMinutes is < MinInterval or > MaxInterval) throw new BadRequestException($"Run every must be between {MinInterval} and {MaxInterval} minutes.");
        var interval = req.IntervalMinutes;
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
        logger.LogInformation("Scheduled job {Id} {State} by {By}", id, active ? "enabled" : "disabled", by.UserId);
    }

    public async Task DeleteAsync(CurrentUser by, long id, CancellationToken ct)
    {
        if ((await JobsAsync(ct)).Any(j => j.Id == id && j.BuiltIn)) throw new BusinessRuleException("A built-in job cannot be deleted. Disable it instead.");
        await db.ExecuteAsync("DELETE FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_JOB_ID=@Id", new { Id = id }, ct: ct);
        var n = await db.ExecuteAsync("DELETE FROM NFA_SCHEDULED_JOBS WHERE NSJ_ID=@Id", new { Id = id }, ct: ct);
        if (n == 0) throw new NotFoundException("Scheduled job not found.");
    }

    public async Task<IReadOnlyList<string>> StepsAsync(long id, CancellationToken ct) =>
        (await db.QueryFirstOrDefaultAsync("SELECT NSJ_ID, NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES FROM NFA_SCHEDULED_JOBS WHERE NSJ_ID=@Id", Row, new { Id = id }, ct: ct)
            ?? throw new NotFoundException("Scheduled job not found.")).Steps;

    public async Task<IReadOnlyList<ScheduledJobLogDto>> LogsAsync(long jobId, CancellationToken ct)
    {
        return await db.QueryAsync(
            "SELECT TOP (100) NSL_ID, NSL_JOB_ID, CONVERT(varchar(19), NSL_RUN_AT, 120) RUN_AT, NSL_STATUS, NSL_DETAIL, ISNULL(NSL_DURATION_MS,0) NSL_DURATION_MS " +
            "FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_JOB_ID=@Id ORDER BY NSL_ID DESC",
            r => new ScheduledJobLogDto(r.Long("NSL_ID"), r.Long("NSL_JOB_ID"), r.Str("RUN_AT"), r.Str("NSL_STATUS"),
                r.StrOrNull("NSL_DETAIL"), r.Int("NSL_DURATION_MS"), ExistingFiles(r.Str("NSL_DETAIL"))),
            new { Id = jobId }, ct: ct);
    }

    private static Job Row(System.Data.Common.DbDataReader r) => new(r.Long("NSJ_ID"), r.Str("NSJ_NAME"), SplitSteps(r.Str("NSJ_STEPS")), r.Int("NSJ_INTERVAL_MINUTES"));

    public async Task<JobRunDto> RunNowAsync(CurrentUser by, long id, CancellationToken ct)
    {
        var job = await db.QueryFirstOrDefaultAsync("SELECT NSJ_ID, NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES FROM NFA_SCHEDULED_JOBS WHERE NSJ_ID=@Id", Row, new { Id = id }, ct: ct)
            ?? throw new NotFoundException("Scheduled job not found.");
        var run = Start(job, by.UserName, stored: true) ?? throw new ConflictException($"'{job.Name}' is running already.");
        logger.LogInformation("Scheduled job {Name} ({Id}) started by {By}", job.Name, id, by.UserId);
        return run.View();
    }

    /// <summary>Times of the built-in jobs while the tables do not exist: the jobs then follow the configuration, as before.</summary>
    private static readonly Dictionary<string, DateTime> WithoutTables = [];

    public async Task RunDueAsync(CancellationToken ct)
    {
        if (!await TablesExistAsync(ct))
        {
            foreach (var (t, i) in SchedulerTasks.All.Select((t, i) => (t, i)))
            {
                var (active, minutes) = t.Default(sp);
                if (!active || (WithoutTables.TryGetValue(t.Key, out var next) && next > DateTime.Now)) continue;
                WithoutTables[t.Key] = DateTime.Now.AddMinutes(minutes);
                Start(new Job(-1 - i, t.Title, [t.Key], minutes), "Schedule", stored: false);
            }
            return;
        }
        await AddBuiltInAsync(ct);
        var due = await db.QueryAsync("SELECT NSJ_ID, NSJ_NAME, NSJ_STEPS, NSJ_INTERVAL_MINUTES FROM NFA_SCHEDULED_JOBS WHERE NSJ_ACTIVE=1 AND (NSJ_NEXT_RUN IS NULL OR NSJ_NEXT_RUN <= GETDATE())", Row, ct: ct);
        foreach (var job in due)
        {
            // The next time is set first: during an IIS recycle two API processes can be alive, and only one of them may run the job.
            var mine = await db.ExecuteAsync(
                "UPDATE NFA_SCHEDULED_JOBS SET NSJ_NEXT_RUN=DATEADD(MINUTE,@Int,GETDATE()) WHERE NSJ_ID=@Id AND NSJ_ACTIVE=1 AND (NSJ_NEXT_RUN IS NULL OR NSJ_NEXT_RUN <= GETDATE())",
                new { Int = Math.Max(1, job.Interval), job.Id }, ct: ct);
            if (mine == 1) Start(job, "Schedule", stored: true);
        }
    }

    /// <summary>Runs the job in the background with its own services. null = it is running already.</summary>
    private JobRun? Start(Job job, string startedBy, bool stored)
    {
        var tasks = job.Steps.Select(k => (Key: k, Info: SchedulerTasks.Find(k))).ToList();
        var run = tracker.TryStart(job.Id, () => new JobRun(job.Id, job.Name, startedBy,
            tasks.SelectMany(t => t.Info is null ? [(t.Key, t.Key)] : t.Info.Steps.Select(s => (t.Key, s)))));
        if (run is null) return null;
        var stop = lifetime.ApplicationStopping;
        _ = Task.Run(async () =>
        {
            using var scope = scopes.CreateScope();
            await ExecuteAsync(scope.ServiceProvider, run, job, tasks, startedBy, stored, stop);
        }, CancellationToken.None);
        return run;
    }

    private async Task ExecuteAsync(IServiceProvider services, JobRun run, Job job, List<(string Key, SchedulerTaskInfo? Info)> tasks, string startedBy, bool stored, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var text = new StringBuilder();
        var ok = true;
        JobProgress.Attach(run);
        foreach (var (key, task) in tasks)
        {
            run.BeginTask(key);
            string message;
            var good = false;
            if (task is null) message = "Unknown task, skipped.";
            else
                try { message = await task.Run(services, ct); good = true; }
                catch (Exception ex)
                {
                    message = ex is AppException ? ex.Message : ct.IsCancellationRequested ? "Stopped, because the application was stopped." : $"Failed. {SaveError.Reason(ex)}";
                    logger.LogError(ex, "Task {Key} of job {Name} failed", key, job.Name);
                    run.AddProblem(string.Empty, SaveError.Reason(ex));
                }
            run.EndTask(key, good, message);
            ok &= good;
            text.AppendLine($"[{task?.Title ?? key}] {message}");
        }
        try { if (services.GetService<JobErrorFiles>()?.Write(tasks[0].Key, run.Problems) is { } file) text.AppendLine($"Error file: {file}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogError(ex, "The error file of job {Name} could not be written", job.Name); }
        var detail = text.ToString().Trim();
        run.Complete(ok, detail);
        JobProgress.Attach(null);
        logger.LogInformation("Scheduled job {Name} ({Id}): {Status} in {Ms} ms", job.Name, job.Id, ok ? "Success" : "Failed", sw.ElapsedMilliseconds);
        // A recycle of the application pool stops running jobs; that is not a failure of the job.
        if (services.GetService<JobFailureMail>() is { } failure)
            if (ok) failure.Succeeded(job.Id);
            else if (!ct.IsCancellationRequested) await failure.SendAsync(services.GetRequiredService<IDbExecutor>(), job.Id, job.Name, startedBy, detail, run.Problems, CancellationToken.None);
        if (!stored) return;
        try
        {
            var store = services.GetRequiredService<IDbExecutor>();
            var status = ok ? "Success" : "Failed";
            // Mail dispatch runs every minute; runs without a mail would fill the history.
            if (startedBy != "Schedule" || !detail.EndsWith(SchedulerTasks.NothingToSend, StringComparison.Ordinal))
                await store.ExecuteAsync("INSERT INTO NFA_SCHEDULED_JOB_LOG (NSL_JOB_ID, NSL_STATUS, NSL_DETAIL, NSL_DURATION_MS) VALUES (@Id, @St, @Detail, @Ms)",
                    new { job.Id, St = status, Detail = detail, Ms = (int)sw.ElapsedMilliseconds }, ct: CancellationToken.None);
            await store.ExecuteAsync("UPDATE NFA_SCHEDULED_JOBS SET NSJ_LAST_RUN=GETDATE(), NSJ_LAST_STATUS=@St, NSJ_NEXT_RUN=DATEADD(MINUTE,@Int,GETDATE()) WHERE NSJ_ID=@Id",
                new { St = status, Int = Math.Max(1, job.Interval), job.Id }, ct: CancellationToken.None);
        }
        catch (Exception ex) { logger.LogError(ex, "The result of job {Name} could not be saved", job.Name); }
    }
}
