using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Tests;

internal static class Profiles
{
    public static UserProfileDto Santosh(int userType = 2) => new(1001, 50123, "SANTOSH DASH", "santosh.dash", "dash.santosh@example.com",
        1, "CEMENT", 11, "RGP", 201, "IT", "Information Technology", userType, "USER", "MANAGER", Array.Empty<string>());
}

internal sealed class FakeUsers : IUserDirectory
{
    public UserProfileDto? Profile = Profiles.Santosh();
    public string? LastLookup;
    public Task<UserProfileDto?> FindByLoginOrEmailAsync(string v, CancellationToken ct) { LastLookup = v; return Task.FromResult(Profile); }
    public Task<UserProfileDto?> FindByIdAsync(long id, CancellationToken ct) => Task.FromResult(Profile?.UserId == id ? Profile : null);
    public Task<PermissionDto> GetPermissionsAsync(long userId, string formId, CancellationToken ct) => Task.FromResult(new PermissionDto(formId, 1, 1, 1, 1, 1, 2));
    public Task<bool> HasAccessAsync(CurrentUser user, string formId, CancellationToken ct) => Task.FromResult(true);
    public Task<IReadOnlyList<string>> AccessibleFormsAsync(long userId, IEnumerable<string> formIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(formIds.ToList());
    public Task<NFA.Api.Services.AccessFacts> AccessFactsAsync(long userId, CancellationToken ct) => Task.FromResult(new NFA.Api.Services.AccessFacts { UserActive = true });
}

internal sealed class FakeCredentials : ICredentialStore
{
    public long? Result;
    public int Calls;
    public Task<long?> ValidateAsync(string u, string p, CancellationToken ct) { Calls++; return Task.FromResult(Result); }
    public Task SetAsync(long id, string u, string p, string by, CancellationToken ct) => Task.CompletedTask;
    public Task<bool> ExistsAsync(long id, CancellationToken ct) => Task.FromResult(Result.HasValue);
}

internal sealed class FakeLdap : ILdapAuthenticator
{
    public LdapResult Result = LdapResult.InvalidCredentials;
    public string? Email;
    public int Calls;
    public Task<(LdapResult Result, string? Email)> AuthenticateAsync(string u, string p, CancellationToken ct) { Calls++; return Task.FromResult((Result, Email)); }
}

internal sealed class FakeEntra : IEntraIdTokenValidator
{
    public string Email = "dash.santosh@example.com";
    public Task<string> ValidateAndGetEmailAsync(string idToken, CancellationToken ct) => Task.FromResult(Email);
}

internal sealed class FakeTokens : ITokenService
{
    private int _n;
    public (string Token, int ExpiresInSeconds) CreateAccessToken(UserProfileDto user, string authMethod) => ($"access-{user.UserId}-{authMethod}", 1800);
    public string CreateRefreshToken() => $"refresh-{++_n}";
    public string Hash(string value) => "H:" + value;
}

internal sealed class FakeRefreshStore : IRefreshTokenStore
{
    public readonly Dictionary<string, (long UserId, string Method, bool Revoked)> Rows = new();
    public Task SaveAsync(long userId, string hash, DateTime exp, string method, string? ip, CancellationToken ct) { Rows[hash] = (userId, method, false); return Task.CompletedTask; }
    public Task<(long UserId, string AuthMethod)?> ConsumeAsync(string hash, string? ip, CancellationToken ct)
    {
        if (!Rows.TryGetValue(hash, out var r) || r.Revoked) return Task.FromResult<(long, string)?>(null);
        Rows[hash] = r with { Revoked = true };
        return Task.FromResult<(long, string)?>((r.UserId, r.Method));
    }
    public Task RevokeAsync(string hash, CancellationToken ct) { if (Rows.TryGetValue(hash, out var r)) Rows[hash] = r with { Revoked = true }; return Task.CompletedTask; }
    public async Task<long?> RevokeReusedAsync(string hash, CancellationToken ct)
    {
        if (!Rows.TryGetValue(hash, out var r) || !r.Revoked) return null;
        await RevokeAllAsync(r.UserId, ct);
        return r.UserId;
    }
    public Task RevokeAllAsync(long userId, CancellationToken ct) { foreach (var k in Rows.Keys.ToList()) if (Rows[k].UserId == userId) Rows[k] = Rows[k] with { Revoked = true }; return Task.CompletedTask; }
}

internal sealed class CapturingLogQueue : IApplicationLogQueue
{
    public readonly List<ApplicationLogEntry> Entries = [];
    public void Enqueue(ApplicationLogEntry entry) => Entries.Add(entry);
}

internal static class Opt
{
    public static IOptions<T> Of<T>(T value) where T : class => Options.Create(value);
}
