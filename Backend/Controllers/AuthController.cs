using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Authentication: domain (LDAP) / saved-credential login, Microsoft Entra ID SSO exchange, refresh, logout, profile.</summary>
[Route("api/auth")]
public sealed class AuthController(IAuthService auth, IOptions<JwtOptions> jwt) : BaseApiController
{
    private readonly JwtOptions _jwt = jwt.Value;

    /// <summary>Domain login (legacy nfaLogin.aspx). Returns a JWT access token; the refresh token is set as an HttpOnly cookie.</summary>
    [HttpPost("ldap/login"), AllowAnonymous, EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<AuthResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var (result, refresh) = await auth.LoginAsync(request, Ip, ct);
        SetRefreshCookie(refresh);
        return Envelope(result, "Login successful.");
    }

    /// <summary>Microsoft sign-in settings for the website and the Android app: one server setting (AzureAd) switches SSO on for both.</summary>
    [HttpGet("sso/config"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<SsoConfigDto>), StatusCodes.Status200OK)]
    public IActionResult SsoConfig([FromServices] IOptions<AzureAdOptions> azure)
    {
        var o = azure.Value;
        return Envelope(o.Enabled
            ? new SsoConfigDto(true, $"{o.Instance.TrimEnd('/')}/{o.TenantId}", o.TenantId, o.ClientId, o.MobileRedirectUri)
            : new SsoConfigDto(false, string.Empty, string.Empty, string.Empty, string.Empty));
    }

    /// <summary>Exchanges a Microsoft Entra ID ID token (website: MSAL, Android app: system browser) for an NFA session.</summary>
    [HttpPost("sso/exchange"), AllowAnonymous, EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<AuthResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Sso([FromBody] SsoExchangeRequest request, CancellationToken ct)
    {
        var (result, refresh) = await auth.SsoExchangeAsync(request, Ip, ct);
        SetRefreshCookie(refresh);
        return Envelope(result, "Login successful.");
    }

    /// <summary>Issues a new access token from the HttpOnly refresh cookie (rotated on every call).</summary>
    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<TokenRefreshDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var cookie = Request.Cookies[_jwt.RefreshCookieName] ?? string.Empty;
        try
        {
            var (result, refresh) = await auth.RefreshAsync(cookie, Ip, ct);
            SetRefreshCookie(refresh);
            return Envelope(result, "Session refreshed.");
        }
        catch (UnauthorizedAppException)
        {
            ClearRefreshCookie();
            throw;
        }
    }

    /// <summary>Revokes the refresh token and clears the cookie.</summary>
    [HttpPost("logout"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[_jwt.RefreshCookieName], ct);
        ClearRefreshCookie();
        return Envelope<object>(null, "Signed out.");
    }

    /// <summary>Current user profile (replaces the legacy nfa_userInfo cookie).</summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<UserProfileDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Me(CancellationToken ct) => Envelope(await auth.GetProfileAsync(CurrentUser.UserId, ct));

    /// <summary>Form permissions of the current user (mstrSQL.getAuthorisation).</summary>
    [HttpGet("permissions/{formId}")]
    [ProducesResponseType(typeof(ApiResponse<PermissionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Permissions([FromRoute] string formId, CancellationToken ct)
    {
        if (!Forms.All.Contains(formId) && !Forms.Menu.Contains(formId)) throw new NotFoundException("Unknown form.");
        return Envelope(await auth.GetPermissionsAsync(CurrentUser.UserId, formId, ct));
    }

    /// <summary>Menu form ids the current user can open (active user, MDM group, individual denial, groups). Used to hide menu items.</summary>
    [HttpGet("forms")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<string>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AccessibleForms([FromServices] IUserDirectory directory, CancellationToken ct) =>
        Envelope(await directory.AccessibleFormsAsync(CurrentUser.UserId, Forms.Menu, ct));

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    private void SetRefreshCookie(string token) =>
        Response.Cookies.Append(_jwt.RefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/api/auth",
            Expires = DateTimeOffset.UtcNow.AddDays(_jwt.RefreshTokenDays), IsEssential = true,
        });

    private void ClearRefreshCookie() =>
        Response.Cookies.Delete(_jwt.RefreshCookieName, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/api/auth" });
}
