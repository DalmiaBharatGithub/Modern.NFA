using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Turns a database error into a sentence for the discrepancy report: which field, which value, why, and the message of SQL Server.</summary>
internal static partial class SaveError
{
    private static readonly (string Column, string Field)[] Fields =
    [
        ("NUM_USER_WITHOUT_DOMAIN", "User"), ("NUM_USER_CODE", "Employee code"), ("NUM_USER_MAIL", "E-mail"), ("NUM_USER_NAME", "Name"), ("NUM_USER_BUSINESS", "Business"), ("NUM_USER_OU", "Operating unit"),
        ("NUM_USER_PRG", "Department"), ("NUM_DESIGNATION", "Designation"), ("NUM_USER_TYPE", "User type"), ("NUM_LINES", "Line"),
    ];

    [GeneratedRegex(@"column '([^']+)'", RegexOptions.IgnoreCase)] private static partial Regex ColumnName();
    [GeneratedRegex(@"duplicate key value is \(([^)]*)\)", RegexOptions.IgnoreCase)] private static partial Regex DuplicateValue();

    public static SqlException? Find(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException) if (ex is SqlException s) return s;
        return null;
    }

    /// <summary>Reason of any other error. Shown to administrators only.</summary>
    public static string Reason(Exception ex) => ex is AppException ? ex.Message : $"{ex.GetType().Name}: {OneLine(ex.GetBaseException().Message)}";

    /// <param name="written">Texts that were to be saved, by column.</param>
    /// <param name="limits">Lengths of the text columns.</param>
    public static (string Field, string Value, string Problem) Explain(int number, string message, IReadOnlyDictionary<string, string> written, IReadOnlyDictionary<string, int> limits)
    {
        var text = OneLine(message);
        var column = ColumnName().Match(text) is { Success: true } c ? c.Groups[1].Value : string.Empty;
        string Value(string col) => written.GetValueOrDefault(col, string.Empty);
        (string, string, string) Result(string col, string value, string why) => (FieldOf(col.Length > 0 ? col : text), value, $"{why} (SQL Server {number}: {text})");
        switch (number)
        {
            case 2601 or 2627:
                var duplicate = DuplicateValue().Match(text) is { Success: true } d ? d.Groups[1].Value : string.Empty;
                // The name of the index does not always contain the column; the value does.
                var same = written.FirstOrDefault(w => w.Value.Length > 0 && duplicate.Split(',').Any(x => x.Trim().Equals(w.Value, StringComparison.OrdinalIgnoreCase))).Key ?? string.Empty;
                return Result(same, duplicate, "Another record in NFA already has this value, and it must be unique");
            case 8152 or 2628:
                var tooLong = written.Where(w => limits.TryGetValue(w.Key, out var max) && w.Value.Length > max).Select(w => w.Key).FirstOrDefault() ?? column;
                return Result(tooLong, Value(tooLong), limits.TryGetValue(tooLong, out var m) && Value(tooLong).Length > m
                    ? $"The text has {Value(tooLong).Length} characters, NFA allows {m}. Shorten it in HR4U" : "A text is longer than its column in NFA");
            case 515: return Result(column, string.Empty, $"The value is missing, but NFA_USER_MASTER.{column} must have one");
            case 547: return Result(column, string.Empty, "The value does not exist in the linked NFA table, or is not allowed");
            case 220 or 232 or 245 or 248 or 8114 or 8115: return Result(column, string.Empty, "The value is not a number, or is too large for the column in NFA");
            case 207 or 208: return Result(column, string.Empty, "A table or column is missing in the NFA database. Run the database scripts of this release");
            case 229 or 230: return Result(column, string.Empty, "The database user of the application may not write to this table");
            case 1205: return Result(string.Empty, string.Empty, "Another process used the same record at the same time. The next synchronisation tries again");
            case -2: return Result(string.Empty, string.Empty, "The database did not answer in time. The next synchronisation tries again");
            default: return Result(column, string.Empty, "The NFA database refused the record");
        }
    }

    private static string FieldOf(string text) => Fields.FirstOrDefault(f => text.Contains(f.Column, StringComparison.OrdinalIgnoreCase)).Field ?? "Database";
    private static string OneLine(string s) => Regex.Replace(s, @"\s+", " ").Trim();
}
