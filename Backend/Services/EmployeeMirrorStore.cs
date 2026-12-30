using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// MSSQL copy of HR4U employee_master (EmployeeMaster:MirrorTable, same column names as MySQL).
/// Upsert: the table's columns are read at run time; MySQL values are copied to the MSSQL columns of the same name
/// (bulk copy into a temp table, then MERGE on the employee code). Identity / computed / rowversion columns and
/// SyncDateColumn are never written by the copy; SyncDateColumn keeps its DEFAULT GETDATE() on insert and is set to
/// GETDATE() when a row actually changes. See Data/Scripts/07_HR4U_Employee_Sync.sql.
/// </summary>
public sealed class EmployeeMirrorStore(
    IDbExecutor db, IDbConnectionFactory factory, IOptions<EmployeeMasterOptions> options, ILogger<EmployeeMirrorStore> logger) : IEmployeeMirrorStore
{
    private static readonly DateTime SqlMinDate = new(1753, 1, 1);
    private static readonly HashSet<string> NotComparable = new(StringComparer.OrdinalIgnoreCase) { "text", "ntext", "image", "xml", "geography", "geometry", "hierarchyid" };

    private EmployeeMasterOptions O => options.Value;
    private EmployeeMasterColumns C => O.Columns;
    private string Table => QuoteTable(O.MirrorTable);

    private EmployeeMasterColumns? _columns;

    /// <summary>Column names as they are spelled in the MSSQL copy (they can differ from MySQL: employee_id / emmployee_id).</summary>
    private async Task<EmployeeMasterColumns> ColumnsAsync(CancellationToken ct)
    {
        if (_columns is not null) return _columns;
        var names = await db.QueryAsync("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(@T)", r => r.Str("name"), new { T = Table }, ct: ct);
        if (names.Count == 0) throw new InvalidOperationException($"EmployeeMaster: table {O.MirrorTable} was not found in the NFA database, or the application login may not read it.");
        var found = C.ResolveIn(names);
        if (found.EmployeeCode.Length == 0) throw new InvalidOperationException($"EmployeeMaster: employee code column '{C.EmployeeCode}' not found in {O.MirrorTable}.");
        return _columns = found;
    }

    private async Task<List<EmployeeMasterRecord>> RowsAsync(string sql, object? param, CancellationToken ct)
    {
        EmployeeMasterColumns? columns = null;
        return (await db.QueryAsync(sql, r => EmployeeRowMapper.Map(r, columns ??= EmployeeRowMapper.Columns(r, C)), param, ct: ct)).OfType<EmployeeMasterRecord>().ToList();
    }

    public async Task<HashSet<string>> GetCodesAsync(CancellationToken ct)
    {
        var code = Q((await ColumnsAsync(ct)).EmployeeCode);
        return (await db.QueryAsync($"SELECT CONVERT(NVARCHAR(100), {code}) CODE FROM {Table} WHERE {code} IS NOT NULL", r => r.Str("CODE"), ct: ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<EmployeeMasterRecord?> FindByEmailAsync(string email, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        return c.Email.Length == 0 ? null : (await RowsAsync($"SELECT TOP(1) * FROM {Table} WHERE {Q(c.Email)} = @Mail", new { Mail = email.Trim() }, ct)).FirstOrDefault();
    }

    public async Task<EmployeeMasterRecord?> FindByCodeAsync(string employeeCode, CancellationToken ct) =>
        (await RowsAsync($"SELECT TOP(1) * FROM {Table} WHERE CONVERT(NVARCHAR(100), {Q((await ColumnsAsync(ct)).EmployeeCode)}) = @Code", new { Code = employeeCode.Trim() }, ct)).FirstOrDefault();

    public Task<List<EmployeeMasterRecord>> GetAllAsync(CancellationToken ct) => RowsAsync($"SELECT * FROM {Table}", null, ct);

    public async Task<List<EmployeeMasterRecord>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var all = new List<EmployeeMasterRecord>();
        var code = Q((await ColumnsAsync(ct)).EmployeeCode);
        foreach (var batch in codes.Chunk(500))
        {
            var p = new DbParams();
            var inList = p.AddList("C", batch);
            all.AddRange(await RowsAsync($"SELECT * FROM {Table} WHERE CONVERT(NVARCHAR(100), {code}) IN ({inList})", p, ct));
        }
        return all;
    }

    public async Task<List<EmployeeMasterRecord>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var c = await ColumnsAsync(ct);
        var like = "%" + text.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
        // CONVERT: the columns may be numeric or (n)text in the copy.
        var where = new[] { c.EmployeeCode, c.Email, c.Name }.Where(n => n.Length > 0).Select(n => $"CONVERT(NVARCHAR(400), {Q(n)}) LIKE @Like");
        return await RowsAsync($"SELECT TOP(@Max) * FROM {Table} WHERE {string.Join(" OR ", where)}", new { Max = max, Like = like }, ct);
    }

    public async Task<(int Inserted, int Updated)> UpsertAsync(IReadOnlyCollection<EmployeeMasterRecord> rows, CancellationToken ct)
    {
        // One row per employee code (MERGE fails on duplicate source keys); keep the most recently updated one.
        var distinct = rows.GroupBy(r => r.EmployeeCode.Trim(), StringComparer.OrdinalIgnoreCase)
                           .Select(g => g.OrderByDescending(r => r.SourceUpdatedOn ?? DateTime.MinValue).First()).ToList();
        if (distinct.Count == 0) return (0, 0);

        await using var cn = (SqlConnection)factory.Create();
        await cn.OpenAsync(ct);

        // ---- MSSQL columns that the copy writes: present in MySQL, not identity / computed / rowversion / sync date ----
        var target = await ReadColumnsAsync(cn, ct);
        var keyName = C.CodeColumnIn(target.Select(c => c.Name));
        var key = target.FirstOrDefault(c => string.Equals(c.Name, keyName, StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidOperationException($"EmployeeMaster: column '{C.EmployeeCode}' not found in {O.MirrorTable}.");
        var sourceNames = distinct.SelectMany(r => r.Values.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cols = target.Where(c => c.Writable && sourceNames.Contains(c.Name)).ToList();
        if (!cols.Contains(key)) cols.Insert(0, key);
        var syncCol = target.FirstOrDefault(c => !string.IsNullOrWhiteSpace(O.SyncDateColumn) && string.Equals(c.Name, O.SyncDateColumn, StringComparison.OrdinalIgnoreCase));

        // ---- rows -> DataTable typed like the MSSQL columns ----
        var table = new DataTable();
        foreach (var c in cols) table.Columns.Add(c.Name, c.ClrType);
        var badColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in distinct)
        {
            var dr = table.NewRow();
            foreach (var c in cols)
            {
                // The key may be spelled differently in MySQL, so it comes from the mapped employee code.
                object? v = c == key ? r.EmployeeCode : null;
                if (c != key) r.Values.TryGetValue(c.Name, out v);
                dr[c.Name] = ConvertTo(v, c, badColumns);
            }
            table.Rows.Add(dr);
        }
        if (badColumns.Count > 0)
            logger.LogWarning("HR4U copy: some values could not be converted and were stored as NULL / truncated in column(s): {Cols}", string.Join(", ", badColumns));

        var (colList, sql) = MergeSql(key, cols, syncCol);

        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        try
        {
            // Temp table with exactly the same column types as the MSSQL table
            await Exec(cn, tx, $"SELECT TOP 0 {colList} INTO #EMP_STAGE FROM {Table}; CREATE TABLE #EMP_ACT (ACT NVARCHAR(10) NOT NULL);", ct);
            using (var bulk = new SqlBulkCopy(cn, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "#EMP_STAGE", BulkCopyTimeout = 300 })
            {
                foreach (DataColumn c in table.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
                await bulk.WriteToServerAsync(table, ct);
            }
            await Exec(cn, tx, sql, ct);

            int inserted = 0, updated = 0;
            await using (var cmd = new SqlCommand("SELECT ACT, COUNT(1) FROM #EMP_ACT GROUP BY ACT", cn, tx))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                {
                    if (rd.GetString(0) == "INSERT") inserted = rd.GetInt32(1);
                    else if (rd.GetString(0) == "UPDATE") updated = rd.GetInt32(1);
                }

            await Exec(cn, tx, "DROP TABLE #EMP_STAGE; DROP TABLE #EMP_ACT;", ct);
            await tx.CommitAsync(ct);
            return (inserted, updated);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* connection already broken */ }
            throw;
        }
    }

    private (string Columns, string Sql) MergeSql(TargetColumn key, List<TargetColumn> cols, TargetColumn? syncCol)
    {
        var colList = string.Join(", ", cols.Select(c => Q(c.Name)));
        var nonKey = cols.Where(c => c != key).ToList();
        var compare = nonKey.Where(c => !NotComparable.Contains(c.SqlType)).ToList();
        var set = nonKey.Select(c => $"T.{Q(c.Name)} = S.{Q(c.Name)}").ToList();
        if (syncCol is not null) set.Add($"T.{Q(syncCol.Name)} = GETDATE()");

        var sql = $"MERGE {Table} WITH (HOLDLOCK) AS T USING #EMP_STAGE AS S ON T.{Q(key.Name)} = S.{Q(key.Name)} ";
        if (set.Count > 0 && compare.Count > 0)
            sql += $"WHEN MATCHED AND EXISTS (SELECT {string.Join(", ", compare.Select(c => "S." + Q(c.Name)))} " +
                   $"EXCEPT SELECT {string.Join(", ", compare.Select(c => "T." + Q(c.Name)))}) THEN UPDATE SET {string.Join(", ", set)} ";
        sql += $"WHEN NOT MATCHED BY TARGET THEN INSERT ({colList}) VALUES ({string.Join(", ", cols.Select(c => "S." + Q(c.Name)))}) " +
               "OUTPUT $action INTO #EMP_ACT (ACT);";   // OUTPUT must go INTO a table because the target has a trigger
        return (colList, sql);
    }

    public async Task<string> MergeSqlAsync(CancellationToken ct)
    {
        await using var cn = (SqlConnection)factory.Create();
        await cn.OpenAsync(ct);
        var target = await ReadColumnsAsync(cn, ct);
        var keyName = C.CodeColumnIn(target.Select(c => c.Name));
        if (target.FirstOrDefault(c => string.Equals(c.Name, keyName, StringComparison.OrdinalIgnoreCase)) is not { } key) return string.Empty;
        var sync = target.FirstOrDefault(c => !string.IsNullOrWhiteSpace(O.SyncDateColumn) && string.Equals(c.Name, O.SyncDateColumn, StringComparison.OrdinalIgnoreCase));
        var cols = target.Where(c => c.Writable || c == key).ToList();
        return MergeSql(key, cols, sync).Sql;
    }

    private sealed record TargetColumn(string Name, Type ClrType, string SqlType, int MaxLength, bool Writable);

    private async Task<List<TargetColumn>> ReadColumnsAsync(SqlConnection cn, CancellationToken ct)
    {
        await using var cmd = new SqlCommand($"SELECT TOP 0 * FROM {Table}", cn);
        await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SchemaOnly, ct);
        return rd.GetColumnSchema().Select(c =>
        {
            var sqlType = c.DataTypeName ?? string.Empty;
            var writable = c.IsIdentity != true && c.IsExpression != true && c.IsReadOnly != true
                           && !sqlType.Equals("timestamp", StringComparison.OrdinalIgnoreCase) && !sqlType.Equals("rowversion", StringComparison.OrdinalIgnoreCase)
                           && !string.Equals(c.ColumnName, O.SyncDateColumn, StringComparison.OrdinalIgnoreCase);
            return new TargetColumn(c.ColumnName, c.DataType ?? typeof(string), sqlType, c.ColumnSize ?? 0, writable);
        }).ToList();
    }

    /// <summary>MySQL value -> value for the MSSQL column type. Unconvertible values become NULL (column is reported once in the log).</summary>
    private static object ConvertTo(object? v, TargetColumn c, HashSet<string> bad)
    {
        if (v is null or DBNull) return DBNull.Value;
        var t = c.ClrType;
        try
        {
            if (t == typeof(string))
            {
                var s = v switch
                {
                    DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    byte[] b => Convert.ToBase64String(b),
                    bool b => b ? "1" : "0",
                    _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty
                };
                if (c.MaxLength is > 0 and < int.MaxValue && s.Length > c.MaxLength) { bad.Add(c.Name); s = s[..c.MaxLength]; }
                return s;
            }
            if (t == typeof(DateTime))
            {
                var d = v is DateTime dt ? dt : DateTime.Parse(Convert.ToString(v, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
                return d < SqlMinDate ? DBNull.Value : d;   // MySQL zero / very old dates do not fit SQL Server datetime
            }
            if (t == typeof(bool)) return v is bool b2 ? b2 : v is string s2 ? s2 is "1" || s2.Equals("true", StringComparison.OrdinalIgnoreCase) || s2.Equals("y", StringComparison.OrdinalIgnoreCase) : Convert.ToInt64(v, CultureInfo.InvariantCulture) != 0;
            if (t == typeof(DateTimeOffset)) return v is DateTime d2 ? new DateTimeOffset(d2) : DateTimeOffset.Parse(Convert.ToString(v, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
            if (t == typeof(TimeSpan)) return v is TimeSpan ts ? ts : TimeSpan.Parse(Convert.ToString(v, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
            if (t == typeof(Guid)) return v is Guid g ? g : Guid.Parse(Convert.ToString(v, CultureInfo.InvariantCulture)!);
            if (t == typeof(byte[])) return v is byte[] bytes ? bytes : System.Text.Encoding.UTF8.GetBytes(Convert.ToString(v, CultureInfo.InvariantCulture)!);
            if (t.IsInstanceOfType(v)) return v;
            if (v is string str && string.IsNullOrWhiteSpace(str)) return DBNull.Value;
            return Convert.ChangeType(v, t, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            bad.Add(c.Name);
            return DBNull.Value;
        }
    }

    private static async Task Exec(SqlConnection cn, SqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, cn, tx) { CommandTimeout = 300 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Bracket-quotes a column / table name (']' escaped), so any name from configuration or the table is safe in SQL.</summary>
    private static string Q(string name)
    {
        var n = name.Trim();
        if (n.Length == 0) throw new InvalidOperationException("EmployeeMaster: empty column name in configuration.");
        return "[" + n.Replace("]", "]]") + "]";
    }

    private static string QuoteTable(string name)
    {
        var parts = name.Trim().Split('.', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 2) throw new InvalidOperationException($"EmployeeMaster: invalid MirrorTable '{name}'.");
        return string.Join('.', parts.Select(Q));
    }
}
