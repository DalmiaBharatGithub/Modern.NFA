using System.Collections.Concurrent;
using NFA.Api.DTOs;

namespace NFA.Api.Services.Scheduler;

/// <summary>
/// Reports the progress of a scheduled job. Services call <see cref="Step"/> and <see cref="Count"/>; outside a job both do nothing,
/// so the same service can be used by a normal request.
/// </summary>
public static class JobProgress
{
    private static readonly AsyncLocal<JobRun?> Current = new();
    public static void Attach(JobRun? run) => Current.Value = run;

    /// <summary>The named step starts; the step before it is complete.</summary>
    public static void Step(string title, string? message = null) => Current.Value?.StartStep(title, message);

    /// <summary>A problem that belongs into the error file of the run.</summary>
    public static void Problem(string item, string problem) => Current.Value?.AddProblem(item, problem);

    /// <summary>n of total within the running step.</summary>
    public static void Count(int n, int total, string? message = null) => Current.Value?.SetCount(n, total, message);
}

/// <summary>One line of the error file of a run.</summary>
public sealed record JobProblem(string Task, string Step, string Item, string Problem);

/// <summary>One run of a job: its steps with status, text and percentage. Read by the Scheduler screen while the job runs.</summary>
public sealed class JobRun(long jobId, string name, string startedBy, IEnumerable<(string Task, string Title)> steps)
{
    public const string Waiting = "WAITING", Running = "RUNNING", Done = "DONE", Failed = "FAILED", Skipped = "SKIPPED";

    private sealed class Entry(string task, string title)
    {
        public readonly string Task = task, Title = title;
        public string Status = Waiting;
        public string Message = string.Empty;
        public int Percent;
        public DateTime? Started, Finished;
    }

    private readonly object _lock = new();
    private readonly List<Entry> _steps = steps.Select(s => new Entry(s.Task, s.Title)).ToList();
    private readonly DateTime _started = DateTime.Now;
    private DateTime? _finished;
    private string _status = Running, _detail = string.Empty, _task = string.Empty;

    public bool IsRunning { get { lock (_lock) return _status == Running; } }

    public void BeginTask(string task)
    {
        lock (_lock)
        {
            _task = task;
            if (_steps.FirstOrDefault(s => s.Task == task) is { } first) Start(first, null);
        }
    }

    public void EndTask(string task, bool ok, string message)
    {
        lock (_lock)
        {
            var mine = _steps.Where(s => s.Task == task).ToList();
            foreach (var s in mine.Where(s => s.Status == Running)) Finish(s, ok);
            // A step that was not needed (nothing to send) or not reached (an error before it).
            foreach (var s in mine.Where(s => s.Status == Waiting)) { s.Status = Skipped; s.Percent = 100; }
            if (mine.LastOrDefault(s => s.Started is not null) is { } last) last.Message = message;
        }
    }

    public void StartStep(string title, string? message)
    {
        lock (_lock)
        {
            var next = _steps.FirstOrDefault(s => s.Task == _task && s.Title == title);
            if (next is null) return;
            foreach (var s in _steps.Where(s => s != next && s.Status == Running)) Finish(s, true);
            Start(next, message);
        }
    }

    public void SetCount(int n, int total, string? message)
    {
        lock (_lock)
        {
            if (_steps.FirstOrDefault(s => s.Status == Running) is not { } s) return;
            s.Percent = total <= 0 ? 0 : Math.Clamp((int)(100L * n / total), 0, 99);
            s.Message = message ?? $"{n} of {total}";
        }
    }

    private readonly List<JobProblem> _problems = [];
    public void AddProblem(string item, string problem)
    {
        lock (_lock) _problems.Add(new JobProblem(_task, _steps.LastOrDefault(s => s.Task == _task && s.Started is not null)?.Title ?? string.Empty, item, problem));
    }
    public IReadOnlyList<JobProblem> Problems { get { lock (_lock) return [.. _problems]; } }

    public void Complete(bool ok, string detail) { lock (_lock) { _status = ok ? Done : Failed; _detail = detail; _finished = DateTime.Now; } }

    private static void Start(Entry s, string? message)
    {
        if (s.Status == Waiting) { s.Status = Running; s.Started = DateTime.Now; }
        if (message is not null) s.Message = message;
    }
    private static void Finish(Entry s, bool ok) { s.Status = ok ? Done : Failed; s.Finished = DateTime.Now; if (ok) s.Percent = 100; }

    public JobRunDto View()
    {
        lock (_lock)
        {
            static string? T(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            static int Ms(DateTime? a, DateTime? b) => a is null ? 0 : (int)((b ?? DateTime.Now) - a.Value).TotalMilliseconds;
            var percent = _status == Done ? 100 : _steps.Count == 0 ? 0 : _steps.Sum(s => s.Percent) / _steps.Count;
            return new JobRunDto(jobId, name, _status, percent, startedBy, T(_started)!, T(_finished), Ms(_started, _finished), _detail,
                _steps.Select(s => new JobStepDto(s.Title, s.Status, s.Percent, s.Message, T(s.Started), Ms(s.Started, s.Finished))).ToList(), JobErrorFiles.NamesIn(_detail));
        }
    }
}

/// <summary>Last or running run of every job in this API process. A job never runs twice at the same time.</summary>
public sealed class JobRunTracker
{
    private readonly ConcurrentDictionary<long, JobRun> _runs = new();
    private readonly object _lock = new();

    public JobRun? Get(long jobId) => _runs.GetValueOrDefault(jobId);

    /// <summary>null = the job is running already.</summary>
    public JobRun? TryStart(long jobId, Func<JobRun> create)
    {
        lock (_lock)
        {
            if (_runs.TryGetValue(jobId, out var r) && r.IsRunning) return null;
            return _runs[jobId] = create();
        }
    }
}
