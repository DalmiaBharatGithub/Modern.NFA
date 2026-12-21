namespace NFA.Api.DTOs;

/// <summary>A task a job can run (from the code catalogue SchedulerTasks).</summary>
public sealed record ScheduledTaskDto(string Key, string Title, string Description);

/// <summary>A configured scheduled job.</summary>
public sealed record ScheduledJobDto(
    long Id, string Name, string? Description, IReadOnlyList<string> Steps, int IntervalMinutes,
    bool Active, string? LastRun, string? NextRun, string? LastStatus);

/// <summary>Create / update a scheduled job. Steps are task keys, in run order.</summary>
public sealed record ScheduledJobRequest(string Name, string? Description, List<string> Steps, int IntervalMinutes, bool Active);

/// <summary>One run of a job.</summary>
public sealed record ScheduledJobLogDto(long Id, long JobId, string RunAt, string Status, string? Detail, int? DurationMs);
