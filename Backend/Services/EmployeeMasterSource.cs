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

    public Task<List<EmployeeMasterRecord>> GetChangedAsync(int lookbackDays, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(C.UpdatedOn)
            ? QueryAsync($"SELECT * FROM {Quote(O.Table)}", null, ct)
            : QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {Quote(C.UpdatedOn)} > CURRENT_DATE - INTERVAL @Days DAY",
                cmd => cmd.Parameters.AddWithValue("@Days", Math.Max(lookbackDays, 0)), ct);

    public Task<List<EmployeeMasterRecord>> GetAllAsync(CancellationToken ct) =>
        QueryAsync($"SELECT * FROM {Quote(O.Table)}", null, ct);

    public async Task<List<string>> GetAllCodesAsync(CancellationToken ct)
    {
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand($"SELECT {Quote(C.EmployeeCode)} FROM {Quote(O.Table)}", cn) { CommandTimeout = O.CommandTimeoutSeconds };
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await rd.ReadAsync(ct))
            if (!rd.IsDBNull(0) && Convert.ToString(rd.GetValue(0), CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } code) list.Add(code);
        return list;
    }

    public async Task<List<EmployeeMasterRecord>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var all = new List<EmployeeMasterRecord>();
        foreach (var batch in codes.Chunk(BatchSize))
        {
            var names = batch.Select((_, i) => $"@c{i}").ToArray();
            all.AddRange(await QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {Quote(C.EmployeeCode)} IN ({string.Join(',', names)})",
                cmd => { for (var i = 0; i < batch.Length; i++) cmd.Parameters.AddWithValue(names[i], batch[i]); }, ct));
        }
        return all;
    }

    public async Task<EmployeeMasterRecord?> FindByEmailAsync(string email, CancellationToken ct) =>
        (await QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {Quote(C.Email)} = @Mail LIMIT 1",
            cmd => cmd.Parameters.AddWithValue("@Mail", email.Trim()), ct)).FirstOrDefault();

    public Task<List<EmployeeMasterRecord>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var where = new List<string> { $"{Quote(C.EmployeeCode)} = @Exact" };
        if (!string.IsNullOrWhiteSpace(C.Email)) where.Add($"{Quote(C.Email)} LIKE @Like");
        if (!string.IsNullOrWhiteSpace(C.Name)) where.Add($"{Quote(C.Name)} LIKE @Like");
        var t = text.Trim();
        var like = "%" + t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return QueryAsync($"SELECT * FROM {Quote(O.Table)} WHERE {string.Join(" OR ", where)} LIMIT @Max",
            cmd => { cmd.Parameters.AddWithValue("@Exact", t); cmd.Parameters.AddWithValue("@Like", like); cmd.Parameters.AddWithValue("@Max", max); }, ct);
    }

    private async Task<List<EmployeeMasterRecord>> QueryAsync(string sql, Action<MySqlCommand>? bind, CancellationToken ct)
    {
        await using var cn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(sql, cn) { CommandTimeout = O.CommandTimeoutSeconds };
        bind?.Invoke(cmd);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<EmployeeMasterRecord>();
        while (await rd.ReadAsync(ct))
            if (EmployeeRowMapper.Map(rd, C) is { } rec) list.Add(rec);
        return list;
    }

    private async Task<MySqlConnection> OpenAsync(CancellationToken ct)
    {
        var cs = configuration.GetConnectionString(O.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(cs)) throw new InvalidOperationException($"EmployeeMaster: connection string '{O.ConnectionStringName}' is not configured.");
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
