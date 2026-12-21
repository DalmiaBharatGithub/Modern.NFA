using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>Validates Microsoft Entra ID (Azure AD) ID tokens against the tenant's OpenID metadata (keys, issuer, audience, lifetime).</summary>
public sealed class EntraIdTokenValidator : IEntraIdTokenValidator
{
    private readonly AzureAdOptions _opt;
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _metadata;
    private readonly ILogger<EntraIdTokenValidator> _logger;

    public EntraIdTokenValidator(IOptions<AzureAdOptions> options, ILogger<EntraIdTokenValidator> logger)
    {
        _opt = options.Value;
        _logger = logger;
        if (_opt.Enabled)
        {
            _metadata = new ConfigurationManager<OpenIdConnectConfiguration>(
                $"{_opt.Authority}/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true });
        }
    }

    public async Task<string> ValidateAndGetEmailAsync(string idToken, CancellationToken ct)
    {
        if (!_opt.Enabled || _metadata is null)
            throw new ServiceUnavailableException("Single sign-on is not enabled on the server.");

        OpenIdConnectConfiguration config;
        try { config = await _metadata.GetConfigurationAsync(ct); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unable to download Entra ID metadata");
            throw new ServiceUnavailableException("Single sign-on is temporarily unavailable. Please use domain login.");
        }

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = config.Issuer,
            ValidAudiences = new[] { _opt.ClientId }.Concat(_opt.AdditionalAudiences),
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
        });
        if (!result.IsValid)
        {
            _logger.LogWarning("Entra ID token rejected: {Reason}", result.Exception?.Message);
            throw new UnauthorizedAppException("Single sign-on failed. Please sign in again.");
        }

        var id = result.ClaimsIdentity;
        var email = id.FindFirst("preferred_username")?.Value ?? id.FindFirst("email")?.Value
                    ?? id.FindFirst("upn")?.Value ?? id.FindFirst(ClaimTypes.Email)?.Value;
        if (string.IsNullOrWhiteSpace(email)) throw new UnauthorizedAppException("Your Microsoft account has no e-mail address.");
        return email.Trim().ToLowerInvariant();
    }
}
