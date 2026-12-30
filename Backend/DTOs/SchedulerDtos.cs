namespace NFA.Api.DTOs;

/// <summary>A task a job can run (from the code catalogue SchedulerTasks).</summary>
public sealed record ScheduledTaskDto(string Key, string Title, string Description);

/// <summary>A scheduled job. ErrorFiles = CSV files of the last run in the history. BuiltIn = delivered with the application: it can be enabled, disabled, run and get another interval, but not be deleted.</summary>
public sealed record ScheduledJobDto(
    long Id, string Name, string? Description, IReadOnlyList<string> Steps, int IntervalMinutes,
    bool Active, string? LastRun, string? NextRun, string? LastStatus, bool BuiltIn = false, bool Running = false, IReadOnlyList<string>? ErrorFiles = null);

/// <summary>Progress of the running (or last) run of a job. Status: RUNNING | DONE | FAILED.</summary>
public sealed record JobRunDto(long JobId, string Name, string Status, int Percent, string StartedBy, string StartedOn, string? FinishedOn, int DurationMs, string Detail, IReadOnlyList<JobStepDto> Steps, IReadOnlyList<string>? ErrorFiles = null);

/// <summary>Status: WAITING | RUNNING | DONE | FAILED | SKIPPED.</summary>
public sealed record JobStepDto(string Title, string Status, int Percent, string Message, string? StartedOn, int DurationMs);

/// <summary>Create / update a scheduled job. Steps are task keys, in run order.</summary>
public sealed record ScheduledJobRequest(string Name, string? Description, List<string> Steps, int IntervalMinutes, bool Active);

/// <summary>One run of a job.</summary>
public sealed record ScheduledJobLogDto(long Id, long JobId, string RunAt, string Status, string? Detail, int? DurationMs, IReadOnlyList<string>? ErrorFiles = null);

/// <summary>A source or destination of a job, shown when the job is opened.</summary>
/// <param name="Role">SOURCE | DESTINATION</param>
/// <param name="Kind">SQL | API | SMTP | FILE</param>
/// <param name="System">Server and database, or address. Never a user name or password.</param>
/// <param name="Text">SQL statement or API request.</param>
/// <param name="Used">false = available, but this job does not use it.</param>
/// <param name="CanTest">The request can be sent with POST jobs/{id}/endpoints/{endpointId}/test. It only reads.</param>
public sealed record JobEndpointDto(string Id, string Task, string Role, string Kind, string Title, string System, string Text, string Note, bool Used, bool CanTest);

/// <summary>Request and response of one test call. Rows = the first rows of the answer; Total = all rows, when known.</summary>
public sealed record JobEndpointTestDto(bool Ok, string Request, string Response, int DurationMs, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, int? Total);
