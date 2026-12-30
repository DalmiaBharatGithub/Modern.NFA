using Microsoft.Extensions.Logging.Abstractions;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

public class AuthServiceTests
{
    private readonly FakeUsers _users = new();
    private readonly FakeCredentials _creds = new();
    private readonly FakeLdap _ldap = new();
    private readonly FakeRefreshStore _refresh = new();

    private MasterPasswordOptions _master = new();   // disabled by default

    private AuthService Create() => new(_users, _creds, _ldap, new FakeEntra(), new FakeTokens(), _refresh,
        Opt.Of(new JwtOptions { RefreshTokenDays = 1 }), Opt.Of(new ApplicationOptions { AdminUserType = 4 }), Opt.Of(_master),
        TimeProvider.System, NullLoggerFactory.Instance);

    private static string TodaysMaster(MasterPasswordOptions o) => AuthService.MasterPasswordFor(DateTimeOffset.Now, o)!;

    [Fact]
    public async Task Master_password_logs_in_any_existing_user_without_directory()
    {
        _master = new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" };
        var (result, _) = await Create().LoginAsync(new LoginRequest { Username = "anyone@example.com", Password = TodaysMaster(_master) }, "10.0.0.1", default);
        Assert.Equal(0, _ldap.Calls);              // directory not consulted
        Assert.Equal(0, _creds.Calls);             // saved credential not consulted
        Assert.Equal("anyone@example.com", _users.LastLookup);
        Assert.Equal("access-1001-master-password", result.AccessToken);
    }

    [Fact]
    public async Task Master_password_is_rejected_when_disabled()
    {
        var pwd = TodaysMaster(new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" });
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => Create().LoginAsync(new LoginRequest { Username = "u@example.com", Password = pwd }, null, default));
        Assert.Equal(1, _ldap.Calls);              // fell through to the normal flow
    }

    [Fact]
    public void Short_prefix_gives_no_master_password()
    {
        Assert.False(new MasterPasswordOptions { Enabled = true, Prefix = "eleven-char" }.Usable);
        Assert.Null(AuthService.MasterPasswordFor(DateTimeOffset.Now, new MasterPasswordOptions { Enabled = true, Prefix = "eleven-char" }));
    }

    [Fact]
    public async Task Short_prefix_works_where_the_environment_allows_it()
    {
        _master = new MasterPasswordOptions { Enabled = true, Prefix = "eleven-char", MinPrefixLength = 1 };
        var (result, _) = await Create().LoginAsync(new LoginRequest { Username = "anyone@example.com", Password = TodaysMaster(_master) }, "::1", default);
        Assert.Equal("access-1001-master-password", result.AccessToken);
        Assert.False(new MasterPasswordOptions { Enabled = true, Prefix = "", MinPrefixLength = 1 }.Usable);
    }

    [Theory]
    [InlineData(false, "unit-test-prefix", "x", "switched off")]
    [InlineData(true, "short", "x", "prefix has 5 characters")]
    [InlineData(true, "unit-test-prefix", "unit-test-prefix20261223", "today it is 20262312")]
    [InlineData(true, "unit-test-prefix", "Unit-test-prefix20262312", "does not begin with the prefix")]
    public void The_log_says_why_the_break_glass_password_was_not_accepted(bool on, string prefix, string typed, string expected)
    {
        var reason = AuthService.BreakGlassReason(typed, new DateTimeOffset(2026, 12, 23, 21, 0, 0, TimeSpan.FromHours(5.5)), new MasterPasswordOptions { Enabled = on, Prefix = prefix });
        Assert.Contains(expected, reason);
        Assert.DoesNotContain("unit-test-prefix", reason);
    }

    [Fact]
    public async Task Wrong_master_password_falls_through_to_the_normal_flow()
    {
        _master = new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" };
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => Create().LoginAsync(new LoginRequest { Username = "u@example.com", Password = "unit-test-prefix00000000" }, null, default));
        Assert.Equal(1, _ldap.Calls);
    }

    [Fact]
    public async Task Master_password_still_needs_an_active_nfa_profile()
    {
        _master = new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" };
        _users.Profile = null;
        await Assert.ThrowsAsync<ForbiddenException>(() => Create().LoginAsync(new LoginRequest { Username = "ghost@example.com", Password = TodaysMaster(_master) }, null, default));
    }

    [Fact]
    public async Task Saved_credential_is_checked_first_and_skips_ldap()
    {
        _creds.Result = 1001;
        var (result, refresh) = await Create().LoginAsync(new LoginRequest { Username = "santosh.dash", Password = "x" }, "10.0.0.1", default);
        Assert.Equal(0, _ldap.Calls);
        Assert.Equal("access-1001-saved-credential", result.AccessToken);
        Assert.Equal("refresh-1", refresh);
        Assert.True(_refresh.Rows.ContainsKey("H:refresh-1"));
    }

    [Fact]
    public async Task Ldap_success_looks_up_profile_by_mail_and_strips_domain_prefix()
    {
        _ldap.Result = LdapResult.Success;
        _ldap.Email = "dash.santosh@example.com";
        var (result, _) = await Create().LoginAsync(new LoginRequest { Username = @"DALMIA\santosh.dash", Password = "x" }, null, default);
        Assert.Equal(1, _creds.Calls);
        Assert.Equal("dash.santosh@example.com", _users.LastLookup);
        Assert.Equal("access-1001-ldap", result.AccessToken);
        Assert.Contains("User", result.User.Roles);
    }

    [Fact]
    public async Task Wrong_password_returns_legacy_message_as_401()
    {
        var ex = await Assert.ThrowsAsync<UnauthorizedAppException>(() => Create().LoginAsync(new LoginRequest { Username = "u", Password = "bad" }, null, default));
        Assert.Equal(AuthService.CredentialError, ex.Message);
        Assert.Equal(401, ex.StatusCode);
    }

    [Fact]
    public async Task Directory_down_returns_503()
    {
        _ldap.Result = LdapResult.ServerUnavailable;
        var ex = await Assert.ThrowsAsync<ServiceUnavailableException>(() => Create().LoginAsync(new LoginRequest { Username = "u", Password = "p" }, null, default));
        Assert.Equal(503, ex.StatusCode);
    }

    [Fact]
    public async Task Authenticated_but_not_registered_returns_403_with_legacy_message()
    {
        _ldap.Result = LdapResult.Success;
        _users.Profile = null;
        var ex = await Assert.ThrowsAsync<ForbiddenException>(() => Create().LoginAsync(new LoginRequest { Username = "u", Password = "p" }, null, default));
        Assert.Equal(AuthService.NotRegistered, ex.Message);
    }

    [Fact]
    public async Task Refresh_token_is_single_use_and_rotated()
    {
        _creds.Result = 1001;
        var svc = Create();
        var (_, first) = await svc.LoginAsync(new LoginRequest { Username = "u", Password = "p" }, null, default);
        var (refreshed, second) = await svc.RefreshAsync(first, null, default);
        Assert.NotEqual(first, second);
        Assert.StartsWith("access-1001", refreshed.AccessToken);
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => svc.RefreshAsync(first, null, default));
    }

    [Fact]
    public async Task Logout_revokes_refresh_token()
    {
        _creds.Result = 1001;
        var svc = Create();
        var (_, token) = await svc.LoginAsync(new LoginRequest { Username = "u", Password = "p" }, null, default);
        await svc.LogoutAsync(token, default);
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => svc.RefreshAsync(token, null, default));
    }

    [Fact]
    public async Task Administrator_user_type_gets_admin_role()
    {
        _users.Profile = Profiles.Santosh(userType: 4);
        _creds.Result = 1001;
        var (result, _) = await Create().LoginAsync(new LoginRequest { Username = "u", Password = "p" }, null, default);
        Assert.Contains("Administrator", result.User.Roles);
    }
}
