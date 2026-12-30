using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Error files of the HR4U synchronisation: CSV files in the folder HR4U of the application log folder, offered for download in User Maintenance.</summary>
public sealed partial class Hr4uIssueLog(IOptions<AppLoggingOptions> logging, IOptions<EmployeeMasterOptions> options, IHostEnvironment env, TimeProvider clock) : IHr4uIssueLog
{
    // The name comes from the browser: only names this class creates are accepted, so no other file can be read.
    [GeneratedRegex(@"\AHR4U_Sync_Errors_\d{8}_\d{6}\.csv\z")]
    private static partial Regex FileName();

    private static readonly object Gate = new();
    private string Folder => Path.Combine(env.ContentRootPath, logging.Value.FilePath, "HR4U");   // an absolute FilePath wins

    public string? Write(IReadOnlyCollection<Hr4uIssue> issues)
    {
        if (issues.Count == 0) return null;
        var csv = new StringBuilder("Employee code,Name,E-mail,Result,Field,HR4U value,Problem\r\n");
        foreach (var i in issues)
            csv.AppendJoin(',', new[] { i.EmployeeCode, i.Name, i.Email, i.Result, i.Field, i.Hr4uValue, i.Problem }.Select(Cell)).Append("\r\n");
        var text = csv.ToString();
        lock (Gate)
        {
            Directory.CreateDirectory(Folder);
            var files = Files();
            // The synchronisation runs every hour; the same problems do not need a new file each time.
            if (files.Count > 0 && File.ReadAllText(files[0].FullName) == text) return files[0].Name;
            var name = $"HR4U_Sync_Errors_{clock.GetLocalNow().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.csv";
            File.WriteAllText(Path.Combine(Folder, name), text, new UTF8Encoding(true));   // BOM: Excel shows special characters correctly
            foreach (var old in files.Skip(Math.Max(options.Value.IssueFilesKept, 1) - 1)) old.Delete();
            return name;
        }
    }

    public IReadOnlyList<Hr4uIssueFileDto> List() => Files().Select(f => new Hr4uIssueFileDto(f.Name, f.LastWriteTime, Math.Max(File.ReadLines(f.FullName).Count() - 1, 0))).ToList();

    public byte[] Read(string name)
    {
        var path = Path.Combine(Folder, FileName().IsMatch(name) ? name : string.Empty);
        return File.Exists(path) ? File.ReadAllBytes(path) : throw new NotFoundException("The file was not found.");
    }

    public bool Exists(string name) => FileName().IsMatch(name) && File.Exists(Path.Combine(Folder, name));

    private List<FileInfo> Files() => !Directory.Exists(Folder) ? []
        : new DirectoryInfo(Folder).EnumerateFiles("HR4U_Sync_Errors_*.csv").Where(f => FileName().IsMatch(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList();

    /// <summary>One line per cell, and a value that Excel would calculate as a formula is shown as text.</summary>
    internal static string Cell(string? value)
    {
        var s = (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.Length > 0 && "=+-@\t".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', ';']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
