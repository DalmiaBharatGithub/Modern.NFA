using NFA.Api.DTOs;
using NFA.Api.Models;

namespace NFA.Api.Interfaces;

/// <summary>In-app scheduler (NFA_SCHEDULED_JOBS): configure jobs that chain built-in tasks on a repeat interval.</summary>
public interface ISchedulerService
{
    /// <summary>The task catalogue a job can chain (from code).</summary>
    IReadOnlyList<ScheduledTaskDto> Tasks();

    Task<IReadOnlyList<ScheduledJobDto>> JobsAsync(CancellationToken ct);
    Task<ScheduledJobDto> SaveAsync(CurrentUser by, long? id, ScheduledJobRequest request, CancellationToken ct);
    Task SetActiveAsync(CurrentUser by, long id, bool active, CancellationToken ct);
    Task DeleteAsync(CurrentUser by, long id, CancellationToken ct);

    /// <summary>Starts a job in the background, whatever its schedule says; returns the first state of the run.</summary>
    Task<JobRunDto> RunNowAsync(CurrentUser by, long id, CancellationToken ct);

    /// <summary>State of the running or last run since the API was started; null = none.</summary>
    JobRunDto? Progress(long id);

    Task<IReadOnlyList<ScheduledJobLogDto>> LogsAsync(long jobId, CancellationToken ct);

    /// <summary>Task keys of a job, in run order.</summary>
    Task<IReadOnlyList<string>> StepsAsync(long id, CancellationToken ct);

    /// <summary>Called by the background worker each tick: run every active job whose next run is due.</summary>
    Task RunDueAsync(CancellationToken ct);
}
