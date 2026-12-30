using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using NFA.Api.Interfaces;
using NFA.Api.Logging;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

public static class AuthenticationSetup
{
    /// <summary>JWT bearer authentication for every API (fallback policy = authenticated user).</summary>
    public static IServiceCollection AddNfaAuthentication(this IServiceCollection services, IConfiguration config)
    {
        var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.RequireHttpsMetadata = true;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = JwtTokenService.GetKey(jwt),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds),
                    NameClaimType = "name",
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role,
                };
                o.Events = new JwtBearerEvents
                {
                    // The token carries the user type, business, unit and department, so an account that was deactivated or changed must not live on until the token expires.
                    OnTokenValidated = async ctx =>
                    {
                        var p = ctx.Principal;
                        if (!long.TryParse(p?.FindFirst(NfaClaims.UserId)?.Value, out var id)) { ctx.Fail("Invalid token."); return; }
                        var sp = ctx.HttpContext.RequestServices;
                        var state = await sp.GetRequiredService<IMemoryCache>().GetOrCreateAsync($"account-state:{id}", async e =>
                        {
                            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
                            return await sp.GetRequiredService<IUserDirectory>().FindByIdAsync(id, CancellationToken.None) is { } u ? $"{u.UserType}|{u.BusinessId}|{u.OuId}|{u.PrgId}" : null;
                        });
                        string? C(string claim) => p!.FindFirst(claim)?.Value;
                        if (state is null || state != $"{C(NfaClaims.UserType)}|{C(NfaClaims.BusinessId)}|{C(NfaClaims.OuId)}|{C(NfaClaims.PrgId)}")
                            ctx.Fail("The account was changed or is no longer active.");
                    },
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        var msg = ctx.AuthenticateFailure is SecurityTokenExpiredException
                            ? "Your session has expired. Please sign in again."
                            : "Authentication is required. Please sign in.";
                        await WriteAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, msg);
                    },
                    OnForbidden = ctx => WriteAsync(ctx.HttpContext, StatusCodes.Status403Forbidden,
                        "You do not have authorisation for this action. Please contact the administrator."),
                };
            });

        services.AddAuthorization(o =>
        {
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        });

        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenStore, SqlRefreshTokenStore>();
        services.AddScoped<ICredentialStore, SqlCredentialStore>();
        services.AddSingleton<ILdapAuthenticator, LdapAuthenticator>();
        services.AddSingleton<IEntraIdTokenValidator, EntraIdTokenValidator>();
        return services;
    }

    private static Task WriteAsync(HttpContext http, int status, string message)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = "application/json";
        var body = ApiResponse<object>.Fail(status, message, null, CorrelationIdMiddleware.Get(http));
        return http.Response.WriteAsync(JsonSerializer.Serialize(body, JsonDefaults.Options));
    }
}
