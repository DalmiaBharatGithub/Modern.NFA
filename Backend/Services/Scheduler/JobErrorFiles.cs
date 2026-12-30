using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Scheduler;

/// <summary>
/// Error files (CSV) of the scheduled jobs. A run with problems writes Job_Errors_&lt;task&gt;_&lt;time&gt;.csv into the folder Scheduler of the application log
/// folder; the HR4U synchronisation has its own file with one line per employee (<see cref="IHr4uIssueLog"/>). The result text of the run contains the names,
/// so the history finds them again without a further database column.
/// </summary>
public sealed partial class JobErrorFiles(IOptions<AppLoggingOptions> logging, IHostEnvironment env, IHr4uIssueLog hr4u, TimeProvider clock)
{
    private const int Kept = 60;   // per task

    [GeneratedRegex(@"\b(?:HR4U_Sync_Errors|Job_Errors_[A-Z_]{1,40})_\d{8}_\d{6}\.csv\b")]
    private static partial Regex InText();
    // The name comes from the browser: only names this class creates are accepted, so no other file can be read.
    [GeneratedRegex(@"\AJob_Errors_[A-Z_]{1,40}_\d{8}_\d{6}\.csv\z")]
    private static partial Regex OwnName();

    private static readonly object Gate = new();
    private string Folder => Path.Combine(env.ContentRootPath, logging.Value.FilePath, "Scheduler");

    public static IReadOnlyList<string> NamesIn(string? detail) => InText().Matches(detail ?? string.Empty).Select(m => m.Value).Distinct().ToList();

    public string? Write(string task, IReadOnlyList<JobProblem> problems)
    {
        if (problems.Count == 0) return null;
        var csv = new StringBuilder("Task,Step,Reference,Problem\r\n");
        foreach (var p in problems) csv.AppendJoin(',', new[] { p.Task, p.Step, p.Item, p.Problem }.Select(Hr4uIssueLog.Cell)).Append("\r\n");
        var text = csv.ToString();
        var prefix = $"Job_Errors_{Regex.Replace(task.ToUpperInvariant(), "[^A-Z_]", "_")}_";
        lock (Gate)
        {
            Directory.CreateDirectory(Folder);
            var files = new DirectoryInfo(Folder).EnumerateFiles(prefix + "*.csv").Where(f => OwnName().IsMatch(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList();
            // Mail dispatch runs every minute; the same error does not need a new file each time.
            if (files.Count > 0 && File.ReadAllText(files[0].FullName) == text) return files[0].Name;
            var name = $"{prefix}{clock.GetLocalNow().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.csv";
            File.WriteAllText(Path.Combine(Folder, name), text, new UTF8Encoding(true));   // BOM: Excel shows special characters correctly
            foreach (var old in files.Skip(Kept - 1)) old.Delete();
            return name;
        }
    }

    public bool Exists(string name) => OwnName().IsMatch(name) ? File.Exists(Path.Combine(Folder, name)) : hr4u.Exists(name);

    public byte[] Read(string name)
    {
        if (!OwnName().IsMatch(name)) return hr4u.Read(name);   // checks the name itself
        var path = Path.Combine(Folder, name);
        return File.Exists(path) ? File.ReadAllBytes(path) : throw new NotFoundException("The file was not found.");
    }
}
