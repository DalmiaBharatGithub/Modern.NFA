using NFA.Api.DTOs;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Interfaces;

/// <summary>Current authenticated user (from JWT claims).</summary>
public interface ICurrentUserAccessor
{
    CurrentUser User { get; }
    CurrentUser? TryGetUser();
}

/// <summary>Issues signed JWT access tokens and opaque refresh tokens.</summary>
public interface ITokenService
{
    (string Token, int ExpiresInSeconds) CreateAccessToken(UserProfileDto user, string authMethod);
    string CreateRefreshToken();
    string Hash(string value);
}

/// <summary>Refresh token persistence (NFA_REFRESH_TOKEN; stores SHA-256 hashes only).</summary>
public interface IRefreshTokenStore
{
    Task SaveAsync(long userId, string tokenHash, DateTime expiresUtc, string authMethod, string? ip, CancellationToken ct);
    Task<(long UserId, string AuthMethod)?> ConsumeAsync(string tokenHash, string? ip, CancellationToken ct);
    Task RevokeAsync(string tokenHash, CancellationToken ct);
    /// <summary>When the token was already used earlier, revokes every open token of its user and returns the user id; otherwise null.</summary>
    Task<long?> RevokeReusedAsync(string tokenHash, CancellationToken ct);
    /// <summary>Ends every session of a user (user deactivated, credential changed).</summary>
    Task RevokeAllAsync(long userId, CancellationToken ct);
}

/// <summary>
/// Saved credentials (NFA_USER_CRED). User name and password are stored ENCRYPTED in SQL Server
/// (ENCRYPTBYKEY, AES-256 symmetric key protected by a certificate) and are decrypted and compared
/// INSIDE SQL Server by a stored procedure – the API never reads a stored password.
/// </summary>
public interface ICredentialStore
{
    Task<long?> ValidateAsync(string userName, string password, CancellationToken ct);
    Task SetAsync(long userId, string userName, string password, string changedBy, CancellationToken ct);
    Task<bool> ExistsAsync(long userId, CancellationToken ct);
}

public enum LdapResult { Success, InvalidCredentials, ServerUnavailable, Disabled, AccountNotFound }

/// <summary>Active Directory bind + mail lookup (legacy IsValidActiveDirectoryUser_1/_2).</summary>
public interface ILdapAuthenticator
{
    Task<(LdapResult Result, string? Email)> AuthenticateAsync(string userName, string password, CancellationToken ct);
}

/// <summary>Validates Microsoft Entra ID tokens (issuer, audience, signature, lifetime) and returns the user's e-mail / UPN.</summary>
public interface IEntraIdTokenValidator
{
    Task<string> ValidateAndGetEmailAsync(string idToken, CancellationToken ct);
}

public interface IAuthService
{
    Task<(AuthResultDto Result, string RefreshToken)> LoginAsync(LoginRequest request, string? ip, CancellationToken ct);
    Task<(AuthResultDto Result, string RefreshToken)> SsoExchangeAsync(SsoExchangeRequest request, string? ip, CancellationToken ct);
    Task<(TokenRefreshDto Result, string RefreshToken)> RefreshAsync(string refreshToken, string? ip, CancellationToken ct);
    Task LogoutAsync(string? refreshToken, CancellationToken ct);
    Task<UserProfileDto> GetProfileAsync(long userId, CancellationToken ct);
    Task<PermissionDto> GetPermissionsAsync(long userId, string formId, CancellationToken ct);
}
