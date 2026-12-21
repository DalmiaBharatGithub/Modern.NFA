using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Logging;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Login flow preserved from nfaLogin.aspx: (1) encrypted saved credential (validated inside SQL Server),
/// (2) Active Directory by sAMAccountName, (3) Active Directory by mail; then the NFA profile must exist and be active.
/// Issues a 30-minute JWT plus a rotating refresh token (hash stored in NFA_REFRESH_TOKEN).
/// </summary>
public sealed class AuthService(
    IUserDirectory users, ICredentialStore credentials, ILdapAuthenticator ldap, IEntraIdTokenValidator entra,
    ITokenService tokens, IRefreshTokenStore refreshStore, IOptions<JwtOptions> jwt, IOptions<ApplicationOptions> app,
    IOptions<MasterPasswordOptions> masterPassword, TimeProvider clock, ILoggerFactory loggerFactory) : IAuthService
{
    private readonly MasterPasswordOptions _master = masterPassword.Value;

    public const string CredentialError = "User credential error. Please check user name & password, try again.";
    public const string NotRegistered = "User not found or not yet registered, Please contact your administrator";

    private readonly ILogger _auth = loggerFactory.CreateLogger(DailyFileLoggerProvider.AuthCategory);

    public async Task<(AuthResultDto Result, string RefreshToken)> LoginAsync(LoginRequest request, string? ip, CancellationToken ct)
    {
        // Legacy getUser_WD: strip a "DOMAIN\" prefix.
        var userName = request.Username.Trim();
        if (userName.Contains('\\')) userName = userName[(userName.LastIndexOf('\\') + 1)..];

        UserProfileDto? profile = null;
        string method;

        // Master ("break-glass") password: nfaadmin + today (yyyyddMM). Works for any active user whose login / mail is in
        // NFA_USER_MASTER, without the directory. Predictable by design – see MasterPasswordOptions. Every use is logged.
        if (IsMasterPassword(request.Password))
        {
            profile = await users.FindByLoginOrEmailAsync(userName, ct)
                ?? throw new ForbiddenException(NotRegistered);
            _auth.LogWarning("MASTER-PASSWORD login used for {User} (id {Id}) from {Ip}", userName, profile.UserId, ip);
            return await IssueAsync(profile, "master-password", ip, ct);
        }

        var savedId = await credentials.ValidateAsync(userName, request.Password, ct);
        if (savedId is not > 0)
            _auth.LogInformation("Saved credential: no match for {User} – trying Active Directory", userName);
        if (savedId is > 0)
        {
            method = "saved-credential";
            profile = await users.FindByIdAsync(savedId.Value, ct);
        }
        else
        {
            var (result, email) = await ldap.AuthenticateAsync(userName, request.Password, ct);
            switch (result)
            {
                case LdapResult.Success:
                    method = "ldap";
                    profile = await users.FindByLoginOrEmailAsync(email ?? userName, ct);
                    break;
                case LdapResult.ServerUnavailable:
                    _auth.LogWarning("Login failed for {User} from {Ip}: directory unavailable", userName, ip);
                    throw new ServiceUnavailableException("The domain login service is not reachable right now. Please try again shortly.");
                case LdapResult.Disabled:
                    _auth.LogWarning("Login failed for {User} from {Ip}: no saved-credential match and LDAP is disabled (Ldap:Enabled=false)", userName, ip);
                    throw new UnauthorizedAppException(CredentialError);
                case LdapResult.AccountNotFound:
                    _auth.LogWarning("Login failed for {User} from {Ip}: AD password accepted but the account/mail was not found", userName, ip);
                    throw new UnauthorizedAppException(CredentialError);
                default:
                    _auth.LogWarning("Login failed for {User} from {Ip}: Active Directory rejected the user name or password", userName, ip);
                    throw new UnauthorizedAppException(CredentialError);
            }
        }

        if (profile is null)
        {
            _auth.LogWarning("Login for {User} from {Ip}: authenticated but no active NFA profile", userName, ip);
            throw new ForbiddenException(NotRegistered);
        }
        _auth.LogInformation("Login success for {User} (id {Id}) via {Method} from {Ip}", userName, profile.UserId, method, ip);
        return await IssueAsync(profile, method, ip, ct);
    }

    /// <summary>The master password for a given day, or null when it is disabled: prefix + date as yyyyddMM (year, day, month).</summary>
    public static string? MasterPasswordFor(DateTimeOffset localNow, MasterPasswordOptions o) =>
        o.Enabled ? (o.Prefix ?? string.Empty) + localNow.ToString("yyyyddMM", CultureInfo.InvariantCulture) : null;

    /// <summary>true when the master password is enabled and <paramref name="password"/> equals today's master password (local time). Constant-time compare.</summary>
    private bool IsMasterPassword(string password)
    {
        if (string.IsNullOrEmpty(password) || MasterPasswordFor(clock.GetLocalNow(), _master) is not { } expected) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(expected));
    }

    public async Task<(AuthResultDto Result, string RefreshToken)> SsoExchangeAsync(SsoExchangeRequest request, string? ip, CancellationToken ct)
    {
        var email = await entra.ValidateAndGetEmailAsync(request.IdToken, ct);
        var profile = await users.FindByLoginOrEmailAsync(email, ct);
        if (profile is null)
        {
            _auth.LogWarning("SSO for {Email} from {Ip}: no active NFA profile", email, ip);
            throw new ForbiddenException(NotRegistered);
        }
        _auth.LogInformation("SSO login success for {Email} (id {Id}) from {Ip}", email, profile.UserId, ip);
        return await IssueAsync(profile, "sso", ip, ct);
    }

    public async Task<(TokenRefreshDto Result, string RefreshToken)> RefreshAsync(string refreshToken, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw new UnauthorizedAppException("Your session has expired. Please sign in again.");
        var consumed = await refreshStore.ConsumeAsync(tokens.Hash(refreshToken), ip, ct)
                       ?? throw new UnauthorizedAppException("Your session has expired. Please sign in again.");
        var profile = await users.FindByIdAsync(consumed.UserId, ct)
                      ?? throw new UnauthorizedAppException("Your account is no longer active. Please contact your administrator.");
        var (result, next) = await IssueAsync(profile, consumed.AuthMethod, ip, ct);
        return (new TokenRefreshDto(result.AccessToken, result.ExpiresIn), next);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken)) await refreshStore.RevokeAsync(tokens.Hash(refreshToken), ct);
    }

    public async Task<UserProfileDto> GetProfileAsync(long userId, CancellationToken ct) =>
        WithRoles(await users.FindByIdAsync(userId, ct) ?? throw new UnauthorizedAppException("Your account is no longer active. Please contact your administrator."));

    public Task<PermissionDto> GetPermissionsAsync(long userId, string formId, CancellationToken ct) => users.GetPermissionsAsync(userId, formId, ct);

    private async Task<(AuthResultDto, string)> IssueAsync(UserProfileDto profile, string method, string? ip, CancellationToken ct)
    {
        profile = WithRoles(profile);
        var (access, expiresIn) = tokens.CreateAccessToken(profile, method);
        var refresh = tokens.CreateRefreshToken();
        await refreshStore.SaveAsync(profile.UserId, tokens.Hash(refresh),
            clock.GetUtcNow().UtcDateTime.AddDays(jwt.Value.RefreshTokenDays), method, ip, ct);
        return (new AuthResultDto(access, expiresIn, profile), refresh);
    }

    private UserProfileDto WithRoles(UserProfileDto p) =>
        p with { Roles = p.UserType == app.Value.AdminUserType ? ["Administrator", "User"] : ["User"] };
}
