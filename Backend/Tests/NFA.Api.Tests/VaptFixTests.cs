using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NFA.Api.Authentication;
using NFA.Api.Interfaces;
using NFA.Api.Logging;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Regression tests for the security fixes of 23 Dec 2026 (Documentation/11_Security_Fixes_and_Deployment.md).</summary>
public class VaptFixTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static AuthService Auth(FakeRefreshStore refresh, FakeLdap ldap, LoginThrottle? throttle = null) =>
        new(new FakeUsers(), new FakeCredentials(), ldap, new FakeEntra(), new FakeTokens(), refresh, Opt.Of(new JwtOptions { RefreshTokenDays = 1 }),
            Opt.Of(new ApplicationOptions { AdminUserType = 4 }), Opt.Of(new MasterPasswordOptions()), TimeProvider.System, NullLoggerFactory.Instance, throttle);

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void Master_password_needs_a_long_prefix(string prefix) =>
        Assert.Null(AuthService.MasterPasswordFor(DateTimeOffset.Now, new MasterPasswordOptions { Enabled = true, Prefix = prefix }));

    [Fact]
    public async Task Five_wrong_passwords_block_the_account_for_fifteen_minutes()
    {
        var clock = new Clock();
        var ldap = new FakeLdap { Result = LdapResult.InvalidCredentials };
        var auth = Auth(new FakeRefreshStore(), ldap, new LoginThrottle(clock));
        var bad = new LoginRequest { Username = "santosh.dash", Password = "wrong" };
        for (var i = 0; i < 5; i++) await Assert.ThrowsAsync<UnauthorizedAppException>(() => auth.LoginAsync(bad, "10.0.0.1", default));
        // Another spelling of the same account does not get around it, and the directory is not asked any more.
        var ex = await Assert.ThrowsAsync<AppException>(() => auth.LoginAsync(new LoginRequest { Username = "DOM\\Santosh.Dash", Password = "right" }, "10.0.0.1", default));
        Assert.Equal(429, ex.StatusCode);
        Assert.Equal(5, ldap.Calls);

        clock.Now += TimeSpan.FromMinutes(16);
        ldap.Result = LdapResult.Success; ldap.Email = "dash.santosh@example.com";
        Assert.NotNull((await auth.LoginAsync(bad, "10.0.0.1", default)).Result);
    }

    [Fact]
    public void Failures_from_many_addresses_count_together()
    {
        var t = new LoginThrottle(new Clock());
        for (var i = 0; i < LoginThrottle.PerUser; i++) { Assert.False(t.IsBlocked("a.user", "10.0.1.99")); t.Failed("a.user", $"10.0.0.{i}"); }
        Assert.True(t.IsBlocked("a.user@example.com", "10.0.1.99"));
        Assert.False(t.IsBlocked("b.user", "10.0.0.1"));
    }

    [Fact]
    public async Task Reused_refresh_token_ends_all_sessions_of_the_user()
    {
        var store = new FakeRefreshStore();
        var auth = Auth(store, new FakeLdap { Result = LdapResult.Success, Email = "dash.santosh@example.com" });
        var (_, first) = await auth.LoginAsync(new LoginRequest { Username = "santosh.dash", Password = "x" }, null, default);
        var (_, second) = await auth.RefreshAsync(first, null, default);
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => auth.RefreshAsync(first, null, default));   // the stolen copy
        await Assert.ThrowsAsync<UnauthorizedAppException>(() => auth.RefreshAsync(second, null, default));  // and the session it came from
    }

    [Fact]
    public void Account_of_another_domain_is_not_matched_by_its_short_name()
    {
        Assert.Contains("(sAMAccountName=ram)", LdapAuthenticator.BuildQuery("ram@corp.example", "corp.example").SamFilter);
        var other = LdapAuthenticator.BuildQuery("ram@other.example", "corp.example").SamFilter;
        Assert.DoesNotContain("sAMAccountName", other);
        Assert.Contains("(userPrincipalName=ram@other.example)", other);
    }

    [Fact]
    public async Task Empty_password_never_reaches_the_directory()
    {
        var ldap = new LdapAuthenticator(Opt.Of(new LdapOptions { Enabled = true, Server = "unused.invalid", Domain = "corp.example" }), NullLogger<LdapAuthenticator>.Instance);
        Assert.Equal(LdapResult.InvalidCredentials, (await ldap.AuthenticateAsync("ram", "", default)).Result);
    }

    [Fact]
    public void Text_in_a_mail_is_encoded()
    {
        var html = NotificationService.E("<img src=x onerror=alert(1)>a & b\n<script>x</script>");
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<script", html);
        Assert.Equal("a  b", MailDispatcher.OneLine("a\r\nb"));
    }

    [Fact]
    public async Task Successful_response_bodies_and_line_breaks_do_not_reach_the_log()
    {
        async Task<ApplicationLogEntry> Run(int status)
        {
            var queue = new CapturingLogQueue();
            var o = Opt.Of(new AppLoggingOptions());
            var mw = new RequestResponseLoggingMiddleware(async c =>
            {
                c.Response.StatusCode = status; c.Response.ContentType = "application/json";
                await c.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("{\"message\":\"m\",\"data\":\"PERSONAL\"}"));
            }, NullLoggerFactory.Instance, queue, new SensitiveDataMasker(o), o);
            var ctx = new DefaultHttpContext();
            ctx.Request.Path = "/api/x\n2026-01-01 forged"; ctx.Request.QueryString = new QueryString("?token=abc123"); ctx.Response.Body = new MemoryStream();
            await mw.InvokeAsync(ctx);
            return queue.Entries.Single();
        }
        var ok = await Run(200);
        Assert.DoesNotContain("PERSONAL", ok.ToString());
        Assert.DoesNotContain("\n2026", ok.ToString());
        Assert.DoesNotContain("abc123", ok.ToString());
        Assert.Contains("PERSONAL", (await Run(400)).ToString());
    }

    [Theory]
    [InlineData(2, 2, true)]     // unchanged account
    [InlineData(4, 2, false)]    // no longer an administrator: the old token stops working
    [InlineData(2, -1, false)]   // deactivated
    [InlineData(2, 2, false, 1)] // moved to another department: the token still has the old code
    public async Task Access_token_is_checked_against_the_current_account(int tokenType, int currentType, bool accepted, int departmentChange = 0)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = new string('k', 48) }).Build();
        var services = new ServiceCollection();
        services.AddLogging(); services.AddMemoryCache(); services.AddNfaAuthentication(config);
        services.AddScoped<IUserDirectory>(_ => new FakeUsers { Profile = currentType < 0 ? null : Profiles.Santosh(currentType) });
        await using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var present = Profiles.Santosh(2);
        var ctx = new TokenValidatedContext(new DefaultHttpContext { RequestServices = sp },
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)), options)
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity([new(NfaClaims.UserId, "1001"), new(NfaClaims.UserType, tokenType.ToString()),
                new(NfaClaims.BusinessId, present.BusinessId.ToString()), new(NfaClaims.OuId, present.OuId.ToString()), new(NfaClaims.PrgId, (present.PrgId + departmentChange).ToString())], "test")),
        };
        await options.Events.OnTokenValidated(ctx);
        Assert.Equal(accepted, ctx.Result?.Failure is null);
    }

    [Fact]
    public void Page_policy_runs_scripts_from_this_site_only()
    {
        Assert.Contains("script-src 'self';", SecurityHeadersMiddleware.PagePolicy);
        Assert.Contains("frame-ancestors 'none'", SecurityHeadersMiddleware.PagePolicy);
        Assert.DoesNotContain("unsafe-eval", SecurityHeadersMiddleware.PagePolicy);
    }
}
