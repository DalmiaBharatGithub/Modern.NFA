using System.Collections;
using System.Data;
using System.Data.Common;
using System.Reflection;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Data;

/// <summary>ADO.NET executor: async, parameterised, connection-per-call (pooled), optional transaction scope.</summary>
public sealed class DbExecutor(IDbConnectionFactory factory, ILogger<DbExecutor> logger) : IDbExecutor
{
    private const int CommandTimeoutSeconds = 60;

    public Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        RunAsync(s => s.QueryAsync(sql, map, param, type, ct), ct);

    public Task<T?> QueryFirstOrDefaultAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        RunAsync(s => s.QueryFirstOrDefaultAsync(sql, map, param, type, ct), ct);

    public Task<int> ExecuteAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        RunAsync(s => s.ExecuteAsync(sql, param, type, ct), ct);

    public Task<object?> ExecuteScalarAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        RunAsync(s => s.ExecuteScalarAsync(sql, param, type, ct), ct);

    public async Task<T> InTransactionAsync<T>(Func<IDbSession, Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(isolation, ct);
        try
        {
            var result = await work(new Session(cn, tx));
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch (Exception rbEx) { logger.LogError(rbEx, "Transaction rollback failed"); }
            throw;
        }
    }

    private async Task<TR> RunAsync<TR>(Func<Session, Task<TR>> fn, CancellationToken ct)
    {
        await using var cn = await OpenAsync(ct);
        return await fn(new Session(cn, null));
    }

    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var cn = factory.Create();
        try
        {
            await cn.OpenAsync(ct);
            return cn;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await cn.DisposeAsync();
            logger.LogError(ex, "Database connection failed");
            throw new ServiceUnavailableException("The database is not reachable right now. Please try again shortly.");
        }
    }

    /// <summary>Command runner bound to a connection (+ optional transaction).</summary>
    private sealed class Session(DbConnection cn, DbTransaction? tx) : IDbSession
    {
        public async Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, object? param, CommandType type, CancellationToken ct)
        {
            await using var cmd = Build(sql, param, type);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var list = new List<T>();
            while (await rd.ReadAsync(ct)) list.Add(map(rd));
            return list;
        }

        public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, Func<DbDataReader, T> map, object? param, CommandType type, CancellationToken ct)
        {
            await using var cmd = Build(sql, param, type);
            await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, ct);
            return await rd.ReadAsync(ct) ? map(rd) : default;
        }

        public async Task<int> ExecuteAsync(string sql, object? param, CommandType type, CancellationToken ct)
        {
            await using var cmd = Build(sql, param, type);
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task<object?> ExecuteScalarAsync(string sql, object? param, CommandType type, CancellationToken ct)
        {
            await using var cmd = Build(sql, param, type);
            var v = await cmd.ExecuteScalarAsync(ct);
            return v is DBNull ? null : v;
        }

        private DbCommand Build(string sql, object? param, CommandType type)
        {
            var cmd = cn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandType = type;
            cmd.CommandTimeout = CommandTimeoutSeconds;
            cmd.Transaction = tx;
            foreach (var (name, value, dbType, size) in Enumerate(param))
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "@" + name;
                p.Value = value ?? DBNull.Value;
                if (dbType.HasValue) p.DbType = dbType.Value;
                else if (value is byte[]) p.DbType = DbType.Binary;
                // Legacy NFA tables use VARCHAR columns: send strings as AnsiString (varchar) so indexes are used
                // without implicit conversion. Pass DbType.String explicitly for NVARCHAR parameters.
                else if (value is string) p.DbType = DbType.AnsiString;
                if (size.HasValue) p.Size = size.Value;
                else if (value is string s) p.Size = s.Length <= 8000 ? 8000 : -1; // stable plan-cache sizes
                cmd.Parameters.Add(p);
            }
            return cmd;
        }

        private static IEnumerable<(string, object?, DbType?, int?)> Enumerate(object? param)
        {
            switch (param)
            {
                case null: yield break;
                case DbParams bag:
                    foreach (var i in bag.Items) yield return i;
                    yield break;
                case IDictionary<string, object?> dict:
                    foreach (var kv in dict) yield return (kv.Key.TrimStart('@'), kv.Value, null, null);
                    yield break;
                default:
                    foreach (var prop in param.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    {
                        var v = prop.GetValue(param);
                        if (v is IEnumerable and not string and not byte[])
                            throw new InvalidOperationException($"Use DbParams.AddList for list parameter '{prop.Name}'.");
                        yield return (prop.Name, v, null, null);
                    }
                    yield break;
            }
        }
    }
}
