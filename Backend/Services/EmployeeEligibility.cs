using System.Globalization;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Requirements 6 and 7.1: an HR4U employee is synchronised and exported only when active and when the e-mail address belongs to an
/// allowed domain. Active = the last working date has not passed and the status column (configured or detected) does not say that the employee has left.
/// A status text that is not known (for example "Serving") counts as active, so nobody is lost because of a new word in HR4U.
/// </summary>
public static class EmployeeEligibility
{
    public static bool IsEligible(EmployeeMasterRecord r, EmployeeMasterOptions o, DateTime today) => HasAllowedDomain(r.Email, o) && IsActive(r, o, today);

    public static bool HasAllowedDomain(string? email, EmployeeMasterOptions o)
    {
        var mail = (email ?? string.Empty).Trim();
        var at = mail.LastIndexOf('@');
        if (at <= 0 || at == mail.Length - 1) return false;
        var domain = mail[(at + 1)..];
        var labels = domain.Split('.');
        return o.AllowedEmailDomains.Any(d => d.Contains('.')
            ? domain.Equals(d, StringComparison.OrdinalIgnoreCase) || domain.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)
            : labels.Contains(d, StringComparer.OrdinalIgnoreCase));
    }

    public static bool IsActive(EmployeeMasterRecord r, EmployeeMasterOptions o, DateTime today)
    {
        return WhyInactive(r, o, today) is null;
    }

    private static readonly string[] LeftValues = ["0", "2", "i", "n", "no", "false", "left", "l", "s"];
    private static readonly string[] LeftWords = ["inactive", "in-active", "in active", "not active", "non active", "non-active", "deactiv", "disabled", "separat", "terminat", "reliev", "retire", "superannuat",
        "left ", "exit", "ex-employee", "ex employee", "abscond", "decease", "death", "dismiss", "discharg", "cease", "closed"];
    private static readonly string[] LeavingWords = ["resign", "notice"];

    /// <summary>Why the employee does not count as active; null = active.</summary>
    public static string? WhyInactive(EmployeeMasterRecord r, EmployeeMasterOptions o, DateTime today)
    {
        var last = LastWorkingDay(r, o);
        if (last is { } day && day.Date < today.Date) return $"The last working date was {day:dd-MMM-yyyy}";
        if (o.Columns.StatusColumnIn(r.Values.Keys) is not { } column) return null;
        var status = StatusOf(r, o);
        if (string.IsNullOrEmpty(status)) return $"{NoStatus} (column {column})";
        if (o.ActiveStatusValues.Contains(status, StringComparer.OrdinalIgnoreCase)) return null;
        // Somebody who has resigned still works until the last working date.
        if (LeavingWords.Any(w => status.Contains(w, StringComparison.OrdinalIgnoreCase))) return last is null && !status.Contains("notice", StringComparison.OrdinalIgnoreCase) ? $"The status is '{status}'" : null;
        return LeftValues.Contains(status, StringComparer.OrdinalIgnoreCase) || LeftWords.Any(w => (status + " ").Contains(w, StringComparison.OrdinalIgnoreCase)) ? $"The status is '{status}'" : null;
    }

    public const string NoStatus = "The employment status is empty in HR4U";

    /// <summary>The status is neither in EmployeeMaster:ActiveStatusValues nor a word for somebody who has left.</summary>
    public static bool IsUnknownStatus(EmployeeMasterRecord r, EmployeeMasterOptions o) =>
        StatusOf(r, o) is { Length: > 0 } s && !o.ActiveStatusValues.Contains(s, StringComparer.OrdinalIgnoreCase);

    public static string? StatusOf(EmployeeMasterRecord r, EmployeeMasterOptions o)
    {
        if (o.Columns.StatusColumnIn(r.Values.Keys) is not { } column) return null;
        var raw = r.Values[column];
        return raw is bool b ? (b ? "1" : "0") : Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim();
    }

    /// <summary>Without a status column only the last working date can tell who has left; say so in the log instead of guessing silently.</summary>
    public static void WarnWhenStatusUnknown(IReadOnlyList<EmployeeMasterRecord> rows, EmployeeMasterOptions o, ILogger logger)
    {
        if (rows.Count > 0 && o.Columns.StatusColumnIn(rows[0].Values.Keys) is null)
            logger.LogWarning("HR4U: no employment status column found in employee_master (columns: {Columns}). Only {Lwd} decides who is active – set EmployeeMaster:Columns:Status.",
                string.Join(", ", rows[0].Values.Keys), o.Columns.LastWorkingDate);
    }

    internal static DateTime? LastWorkingDay(EmployeeMasterRecord r, EmployeeMasterOptions o)
    {
        var column = o.Columns.ResolveIn(r.Values.Keys).LastWorkingDate;
        if (column.Length == 0 || !r.Values.TryGetValue(column, out var v) || v is null) return null;
        if (v is DateTime d) return d.Year > 1900 ? d : null;
        return DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out var p) && p.Year > 1900 ? p : null;
    }
}
