using System.Data.Common;
using System.Globalization;

namespace NFA.Api.Data;

/// <summary>Null-safe, type-tolerant column readers (legacy columns mix varchar/int/decimal types).</summary>
public static class DataReaderExtensions
{
    private static object? Raw(DbDataReader r, string col)
    {
        var o = r.GetOrdinal(col);
        return r.IsDBNull(o) ? null : r.GetValue(o);
    }

    public static bool Has(this DbDataReader r, string col)
    {
        for (var i = 0; i < r.FieldCount; i++)
            if (string.Equals(r.GetName(i), col, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string Str(this DbDataReader r, string col) => Convert.ToString(Raw(r, col), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
    public static string? StrOrNull(this DbDataReader r, string col) => Raw(r, col) is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() : null;

    public static int Int(this DbDataReader r, string col) => Raw(r, col) is { } v && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? (int)d : 0;
    public static int? IntN(this DbDataReader r, string col) => Raw(r, col) is { } v && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? (int)d : (int?)null;
    public static long Long(this DbDataReader r, string col) => Raw(r, col) is { } v && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? (long)d : 0;
    public static decimal Dec(this DbDataReader r, string col) => Raw(r, col) is { } v && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;
    public static decimal? DecN(this DbDataReader r, string col) => Raw(r, col) is { } v && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null;

    public static DateTime? Date(this DbDataReader r, string col)
    {
        var v = Raw(r, col);
        return v switch
        {
            null => null,
            DateTime dt => dt,
            DateTimeOffset dto => dto.DateTime,
            _ => DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                 || DateTime.TryParseExact(Convert.ToString(v, CultureInfo.InvariantCulture), ["dd-MM-yyyy", "dd-MM-yyyy HH:mm:ss", "MMM dd yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d)
                 ? d : null,
        };
    }

    /// <summary>Legacy text was stored with '' and ^ in place of quotes – undo for display.</summary>
    public static string Text(this DbDataReader r, string col) => r.Str(col).Replace("''", "'").Replace('^', '\'');
}
