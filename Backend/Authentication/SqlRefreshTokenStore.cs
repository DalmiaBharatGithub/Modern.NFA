using NFA.Api.Interfaces;

namespace NFA.Api.Authentication;

/// <summary>Refresh tokens are single-use (rotated on every refresh) and stored as SHA-256 hashes.</summary>
public sealed class SqlRefreshTokenStore(IDbExecutor db, TimeProvider clock) : IRefreshTokenStore
{
    public Task SaveAsync(long userId, string tokenHash, DateTime expiresUtc, string authMethod, string? ip, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO NFA_REFRESH_TOKEN (NRT_TOKEN_HASH, NRT_USER_ID, NRT_AUTH_METHOD, NRT_EXPIRES_UTC, NRT_CREATED_UTC, NRT_CREATED_IP) " +
            "VALUES (@Hash, @UserId, @Method, @Expires, SYSUTCDATETIME(), @Ip)",
            new { Hash = tokenHash, UserId = userId, Method = authMethod, Expires = expiresUtc, Ip = ip }, ct: ct);

    public async Task<(long UserId, string AuthMethod)?> ConsumeAsync(string tokenHash, string? ip, CancellationToken ct)
    {
        // Atomically revoke and return the row – a token can be used only once.
        var row = await db.QueryFirstOrDefaultAsync(
            "UPDATE NFA_REFRESH_TOKEN SET NRT_REVOKED_UTC = SYSUTCDATETIME(), NRT_REVOKED_IP = @Ip " +
            "OUTPUT inserted.NRT_USER_ID, inserted.NRT_AUTH_METHOD, inserted.NRT_EXPIRES_UTC " +
            "WHERE NRT_TOKEN_HASH = @Hash AND NRT_REVOKED_UTC IS NULL",
            r => (UserId: r.GetInt64(0), Method: r.GetString(1), Expires: r.GetDateTime(2)),
            new { Hash = tokenHash, Ip = ip }, ct: ct);
        if (row == default || row.Expires <= clock.GetUtcNow().UtcDateTime) return null;
        return (row.UserId, row.Method);
    }

    public Task RevokeAsync(string tokenHash, CancellationToken ct) =>
        db.ExecuteAsync("UPDATE NFA_REFRESH_TOKEN SET NRT_REVOKED_UTC = SYSUTCDATETIME() WHERE NRT_TOKEN_HASH = @Hash AND NRT_REVOKED_UTC IS NULL",
            new { Hash = tokenHash }, ct: ct);
}
