using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MySqlConnector;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Reads HR4U employees from the MySQL replica (nintex_workflow.employee_master). Read-only.</summary>
public sealed partial class EmployeeMasterSource(IConfiguration configuration, IOptions<EmployeeMasterOptions> options) : IEmployeeMasterSource
{
    private const int BatchSize = 500;

    [GeneratedRegex("^[A-Za-z0-9_]+(\\.[A-Za-z0-9_]+)?$")]
    private static partial Regex IdentifierRegex();

    private EmployeeMasterOptions O => options.Value;
    private EmployeeMasterColumns C => O.Columns;

    public async Task<List<EmployeeMasterRecord>> GetChangedAsync(int lookbackDays, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        return c.UpdatedOn.Length == 0
            ? await GetAllAsync(ct)
            : await QueryAsync(ChangedSql(O.Table, c.UpdatedOn),
                cmd => cmd.Parameters.AddWithValue("@Days", Math.Max(lookbackDays, 0)), ct);
    }

    // The statements are also shown on the Scheduler screen, so they are written once.
    internal static string ChangedSql(string table, string updatedOn) => updatedOn.Length == 0 ? $"SELECT * FROM {Quote(table)}"
        : $"SELECT * FROM {Quote(table)} WHERE {Quote(updatedOn)} > CURRENT_DATE - INTERVAL @Days DAY";
    internal static string CodesSql(string table, string code) => $"SELECT {Quote(code)} FROM {Quote(table)}";
    internal static string ByCodesSql(string table, string code, string list) => $"SELECT * FROM {Quote(table)} WHERE {Quote(code)} IN ({list})";

    public async Task<(string Sql, int Total, List<EmployeeMasterRecord> Rows)> PreviewChangedAsync(int lookbackDays, int rows, CancellationToken ct)
    {
        var sql = ChangedSql(O.Table, (await ColumnsAsync(ct)).UpdatedOn);
        void Bind(MySqlCommand cmd) { if (sql.Contains("@Days")) cmd.Parameters.AddWithValue("@Days", Math.Max(lookbackDays, 0)); }
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand("SELECT COUNT(*)" + sql["SELECT *".Length..], cn) { CommandTimeout = O.CommandTimeoutSeconds };
        Bind(cmd);
        var total = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        return (sql, total, await QueryAsync($"{sql} LIMIT {rows}", Bind, ct));
    }

    internal static string PeriodSql(string table, params string[] columns) =>
        $"SELECT * FROM {Quote(table)} WHERE {string.Join(" OR ", columns.Select(c => $"({Quote(c)} >= @From AND {Quote(c)} < @To)"))} ORDER BY {Quote(columns[^1])} DESC LIMIT @Max";

    public async Task<(List<EmployeeMasterRecord> Rows, string CreatedOn, string UpdatedOn)> GetByPeriodAsync(DateTime from, DateTime to, bool created, bool modified, int max, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        var columns = new[] { created ? c.CreatedOn : string.Empty, modified ? c.UpdatedOn : string.Empty }.Where(x => x.Length > 0).ToArray();
        if (columns.Length == 0) return ([], c.CreatedOn, c.UpdatedOn);
        var rows = await QueryAsync(PeriodSql(O.Table, columns), cmd =>
        {
            cmd.Parameters.AddWithValue("@From", from.Date);
            cmd.Parameters.AddWithValue("@To", to.Date.AddDays(1));
            cmd.Parameters.AddWithValue("@Max", max);
        }, ct);
        return (rows, c.CreatedOn, c.UpdatedOn);
    }

    public Task<List<EmployeeMasterRecord>> GetAllAsync(CancellationToken ct) =>
        QueryAsync($"SELECT * FROM {Quote(O.Table)}", null, ct);

    public async Task<List<string>> GetAllCodesAsync(CancellationToken ct)
    {
        var code = (await ColumnsAsync(ct)).EmployeeCode;
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(CodesSql(O.Table, code), cn) { CommandTimeout = O.CommandTimeoutSeconds };
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await rd.ReadAsync(ct))
            if (!rd.IsDBNull(0) && Convert.ToString(rd.GetValue(0), CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } value) list.Add(value);
        return list;
    }

    public async Task<List<EmployeeMasterRecord>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var all = new List<EmployeeMasterRecord>();
        var code = (await ColumnsAsync(ct)).EmployeeCode;
        foreach (var batch in codes.Chunk(BatchSize))
        {
            var names = batch.Select((_, i) => $"@c{i}").ToArray();
            all.AddRange(await QueryAsync(ByCodesSql(O.Table, code, string.Join(',', names)),
                cmd => { for (var i = 0; i < batch.Length; i++) cmd.Parameters.AddWithValue(names[i], batch[i]); }, ct));
        }
        return all;
    }

    public async Task<EmployeeMasterRecord?> FindByEmailAsync(string email, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        if (c.Email.Length == 0) return null;
        return (await QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {Quote(c.Email)} = @Mail LIMIT 1", cmd => cmd.Parameters.AddWithValue("@Mail", email.Trim()), ct)).FirstOrDefault();
    }

    public async Task<List<EmployeeMasterRecord>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        var where = new[] { c.EmployeeCode, c.Email, c.Name }.Where(n => n.Length > 0).Select(n => $"{Quote(n)} LIKE @Like");
        var like = "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return await QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {string.Join(" OR ", where)} LIMIT @Max",
            cmd => { cmd.Parameters.AddWithValue("@Like", like); cmd.Parameters.AddWithValue("@Max", max); }, ct);
    }

    private async Task<List<EmployeeMasterRecord>> QueryAsync(string sql, Action<MySqlCommand>? bind, CancellationToken ct)
    {
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(sql, cn) { CommandTimeout = O.CommandTimeoutSeconds };
        bind?.Invoke(cmd);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<EmployeeMasterRecord>();
        var columns = EmployeeRowMapper.Columns(rd, C);
        while (await rd.ReadAsync(ct))
            if (EmployeeRowMapper.Map(rd, columns) is { } rec) list.Add(rec);
        return list;
    }

    private EmployeeMasterColumns? _columns;

    /// <summary>Column names as they are spelled in the MySQL table.</summary>
    private async Task<EmployeeMasterColumns> ColumnsAsync(CancellationToken ct)
    {
        if (_columns is not null) return _columns;
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand($"SELECT * FROM {Quote(O.Table)} LIMIT 0", cn) { CommandTimeout = O.CommandTimeoutSeconds };
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var found = EmployeeRowMapper.Columns(rd, C);
        if (found.EmployeeCode.Length == 0)
            throw new InvalidOperationException($"EmployeeMaster: employee code column '{C.EmployeeCode}' not found in MySQL table {O.Table}. Set EmployeeMaster:Columns:EmployeeCode.");
        return _columns = found;
    }

    private async Task<MySqlConnection> OpenAsync(CancellationToken ct)
    {
        var cs = configuration.GetConnectionString(O.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(cs)) throw new InvalidOperationException($"EmployeeMaster: connection string '{O.ConnectionStringName}' is not configured.");
        try { cs = new MySqlConnectionStringBuilder(cs).ConnectionString; }
        catch (ArgumentException)
        {
            // The original message can contain a part of the text, and so of the password.
            throw new BusinessRuleException($"The connection string ConnectionStrings__{O.ConnectionStringName} (HR4U) is not valid. It must start with 'Server=' and have the form Server=…;Port=…;Database=…;User ID=…;Password=…. Correct it in web.config.");
        }
        var cn = new MySqlConnection(cs);
        await cn.OpenAsync(ct);
        return cn;
    }

    /// <summary>Table / column names come from configuration; only plain identifiers are accepted and they are back-tick quoted.</summary>
    private static string Quote(string identifier)
    {
        var id = identifier.Trim();
        if (!IdentifierRegex().IsMatch(id))
            throw new InvalidOperationException($"EmployeeMaster: invalid MySQL identifier '{identifier}' in configuration.");
        return string.Join('.', id.Split('.').Select(p => $"`{p}`"));
    }
}
