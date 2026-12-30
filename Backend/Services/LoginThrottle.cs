using System.Collections.Concurrent;

namespace NFA.Api.Services;

/// <summary>
/// Slows down password guessing on one account: 5 failures from one address, or 20 from all addresses, block that user name for 15 minutes.
/// The answer is the same for unknown user names. Kept in memory per server; the per-address request limit in Program.cs applies as well.
/// </summary>
public sealed class LoginThrottle(TimeProvider clock)
{
    public const int PerAddress = 5, PerUser = 20;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<string, (int Count, DateTimeOffset Until)> _failures = new(StringComparer.OrdinalIgnoreCase);

    public bool IsBlocked(string user, string? ip) => Count(ByUser(user)) >= PerUser || Count(ByAddress(user, ip)) >= PerAddress;

    public void Failed(string user, string? ip)
    {
        var now = clock.GetUtcNow();
        if (_failures.Count > 10_000)
            foreach (var old in _failures.Where(f => f.Value.Until <= now).ToList()) _failures.TryRemove(old);
        foreach (var key in new[] { ByUser(user), ByAddress(user, ip) })
            _failures.AddOrUpdate(key, _ => (1, now + Window), (_, f) => f.Until <= now ? (1, now + Window) : (f.Count + 1, now + Window));
    }

    public void Succeeded(string user, string? ip)
    {
        _failures.TryRemove(ByUser(user), out _);
        _failures.TryRemove(ByAddress(user, ip), out _);
    }

    private int Count(string key) => _failures.TryGetValue(key, out var f) && f.Until > clock.GetUtcNow() ? f.Count : 0;
    private static string Name(string user) => user.Split('@')[0].Trim();
    private static string ByUser(string user) => "u|" + Name(user);
    private static string ByAddress(string user, string? ip) => $"a|{Name(user)}|{ip}";
}
