using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>HS256-signed JWT access tokens + random opaque refresh tokens.</summary>
public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JwtOptions _opt = options.Value;

    public (string Token, int ExpiresInSeconds) CreateAccessToken(UserProfileDto user, string authMethod)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(_opt.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Name, user.UserName),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(NfaClaims.UserId, user.UserId.ToString()),
            new(NfaClaims.UserCode, user.UserCode.ToString()),
            new(NfaClaims.LoginName, user.LoginName),
            new(NfaClaims.BusinessId, user.BusinessId.ToString()),
            new(NfaClaims.OuId, user.OuId.ToString()),
            new(NfaClaims.PrgId, user.PrgId.ToString()),
            new(NfaClaims.UserType, user.UserType.ToString()),
            new(NfaClaims.BusinessName, user.BusinessName),
            new(NfaClaims.OuName, user.OuName),
            new(NfaClaims.PrgName, user.PrgName),
            new(NfaClaims.DeptName, user.DeptName),
            new(NfaClaims.UserTypeName, user.UserTypeName),
            new(NfaClaims.AuthMethod, authMethod),
        };
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _opt.Issuer,
            Audience = _opt.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(GetKey(_opt), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), (int)(expires - now).TotalSeconds);
    }

    public string CreateRefreshToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));

    public string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static SymmetricSecurityKey GetKey(JwtOptions opt)
    {
        if (string.IsNullOrWhiteSpace(opt.SigningKey) || opt.SigningKey.Length < 32 || opt.SigningKey.StartsWith("__SET"))
            throw new InvalidOperationException("Jwt:SigningKey must be configured (32+ characters) via environment variable or user-secrets.");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(opt.SigningKey)) { KeyId = "nfa-hs256" };
    }
}
