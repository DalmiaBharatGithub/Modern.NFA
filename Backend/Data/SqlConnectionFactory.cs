using System.Data.Common;
using Microsoft.Data.SqlClient;
using NFA.Api.Interfaces;

namespace NFA.Api.Data;

/// <summary>SQL Server connection factory. Connection string comes from configuration (ConnectionStrings:NfaDb).</summary>
public sealed class SqlConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public SqlConnectionFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("NfaDb")
            ?? throw new InvalidOperationException("Connection string 'NfaDb' is not configured.");
    }

    public DbConnection Create() => new SqlConnection(_connectionString);
}
