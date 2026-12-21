using System.Data;
using System.Data.Common;

namespace NFA.Api.Interfaces;

/// <summary>Creates open-able database connections (SQL Server). Only implementation knows the provider.</summary>
public interface IDbConnectionFactory
{
    DbConnection Create();
}

/// <summary>Parameterised, async ADO.NET access. Every value is sent as a parameter – no string concatenation of input.</summary>
public interface IDbSession
{
    Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default);
    Task<T?> QueryFirstOrDefaultAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default);
    Task<int> ExecuteAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default);
    Task<object?> ExecuteScalarAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default);
}

public interface IDbExecutor : IDbSession
{
    /// <summary>Runs <paramref name="work"/> inside one connection + transaction; commits on success, rolls back on error.</summary>
    Task<T> InTransactionAsync<T>(Func<IDbSession, Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
}
