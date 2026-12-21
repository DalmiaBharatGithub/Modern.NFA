using System.Data;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>
/// Saved-credential check (legacy auth_SavedCRED). The user name and password are encrypted at rest in NFA_USER_CRED
/// (AES-256 symmetric key NFA_CRED_KEY protected by certificate NFA_CRED_CERT). Decryption and comparison happen
/// inside SQL Server in dbo.NFA_SP_USER_CRED_VALIDATE; the API only receives the matching user id.
/// See Data/Scripts/02_Credential_Encryption.sql.
/// </summary>
public sealed class SqlCredentialStore(IDbExecutor db, IOptions<CredentialStoreOptions> options, ILogger<SqlCredentialStore> logger) : ICredentialStore
{
    private readonly CredentialStoreOptions _opt = options.Value;

    public async Task<long?> ValidateAsync(string userName, string password, CancellationToken ct)
    {
        if (!_opt.Enabled) return null;
        try
        {
            var p = new DbParams()
                .Add("UserName", userName, DbType.String, 100)
                .Add("Password", password, DbType.String, 128);
            var id = await db.ExecuteScalarAsync(_opt.ValidateProcedure, p, CommandType.StoredProcedure, ct);
            return id is null ? null : Convert.ToInt64(id) is var v && v > 0 ? v : null;
        }
        catch (AppException) { throw; }
        catch (Exception ex)
        {
            // Never log the password. A failing credential store must not block LDAP login.
            logger.LogError(ex, "Saved credential check failed for {User} (procedure {Proc}) – continuing with Active Directory", userName, _opt.ValidateProcedure);
            return null;
        }
    }

    public async Task SetAsync(long userId, string userName, string password, string changedBy, CancellationToken ct)
    {
        var p = new DbParams()
            .Add("UserId", userId)
            .Add("UserName", userName, DbType.String, 100)
            .Add("Password", password, DbType.String, 128)
            .Add("ChangedBy", changedBy, DbType.String, 100);
        try
        {
            await db.ExecuteAsync(_opt.SetProcedure, p, CommandType.StoredProcedure, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is >= 50001 and <= 50003)
        {
            // Business errors raised by NFA_SP_USER_CRED_SET (THROW 5000x) – message contains no secret.
            throw ex.Number == 50003 ? new ConflictException(ex.Message) : new BadRequestException(ex.Message);
        }
    }

    public async Task<bool> ExistsAsync(long userId, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM dbo.NFA_V_USER_CRED_STATUS WHERE NUC_USER_ID = @UserId AND HAS_CREDENTIAL = 1", new { UserId = userId }, ct: ct) ?? 0) > 0;
}
