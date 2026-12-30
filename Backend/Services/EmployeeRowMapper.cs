using System.Data.Common;
using System.Globalization;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Maps one employee_master row (MySQL or its MSSQL copy – same column names) to <see cref="EmployeeMasterRecord"/>.</summary>
internal static class EmployeeRowMapper
{
    public static EmployeeMasterColumns Columns(DbDataReader rd, EmployeeMasterColumns configured) =>
        configured.ResolveIn(Enumerable.Range(0, rd.FieldCount).Select(rd.GetName));

    /// <param name="c">Columns that exist in the row (<see cref="Columns"/>).</param>
    public static EmployeeMasterRecord? Map(DbDataReader rd, EmployeeMasterColumns c)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rd.FieldCount; i++)
        {
            object? v;
            try { v = rd.IsDBNull(i) ? null : rd.GetValue(i); }
            catch (InvalidCastException) { v = null; }   // e.g. MySQL zero dates
            catch (FormatException) { v = null; }
            values[rd.GetName(i)] = v;
        }

        string? Get(string column) =>
            string.IsNullOrWhiteSpace(column) || !values.TryGetValue(column, out var v) || v is null ? null
            : (v is DateTime d ? d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture))?.Trim() is { Length: > 0 } s ? s : null;

        var code = c.CodeColumnIn(values.Keys) is { } key ? Get(key) : null;
        if (code is null) return null;
        DateTime? updatedOn = !string.IsNullOrWhiteSpace(c.UpdatedOn) && values.TryGetValue(c.UpdatedOn, out var u) && u is DateTime ud ? ud : null;

        var name = Get(c.Name);
        if (c.Name.Equals("first_name", StringComparison.OrdinalIgnoreCase))
            name = string.Join(' ', new[] { name, Get("middle_name"), Get("last_name") }.Where(x => x is not null));
        return new EmployeeMasterRecord(
            code, EmployeeMasterRecord.ParseCode(code), name ?? string.Empty, Get(c.Email) ?? string.Empty, Get(c.Login),
            Get(c.Business), Get(c.OperatingUnit), Get(c.Department), Get(c.Designation), updatedOn, values, Get(c.Line), Get(c.Job));
    }
}
