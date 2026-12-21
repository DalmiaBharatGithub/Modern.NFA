using System.DirectoryServices.Protocols;
using System.Net;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>
/// Active Directory login, ported from nfaLogin.aspx IsValidActiveDirectoryUser_1 / _2:
/// <list type="number">
/// <item>Bind to LDAP://{Server} as <c>{username}@{Domain}</c> with Windows "Secure" authentication (Negotiate, signed + sealed).</item>
/// <item>Read <c>mail</c> of the account found by <c>sAMAccountName</c> (IsValidActiveDirectoryUser_1).</item>
/// <item>If not found, read <c>mail</c> by the mail address (IsValidActiveDirectoryUser_2).</item>
/// </list>
/// Differences from the legacy code (security): the user name is LDAP-escaped, and the searches do not use the legacy
/// trailing <c>*</c> on sAMAccountName (a prefix match could return another person's mailbox, e.g. "ram" → "ramesh").
/// The mail search keeps the legacy intent: "dash.santosh" finds "dash.santosh@&lt;any domain&gt;".
/// A directory that cannot be reached returns <see cref="LdapResult.ServerUnavailable"/> (the legacy code reported it as a wrong password).
/// </summary>
public sealed class LdapAuthenticator(IOptions<LdapOptions> options, ILogger<LdapAuthenticator> logger) : ILdapAuthenticator
{
    private readonly LdapOptions _opt = options.Value;
    private const int InvalidCredentials = 49;

    public Task<(LdapResult Result, string? Email)> AuthenticateAsync(string userName, string password, CancellationToken ct)
    {
        if (!_opt.Enabled) return Task.FromResult<(LdapResult, string?)>((LdapResult.Disabled, null));
        return Task.Run(() => Authenticate(userName, password), ct);
    }

    /// <summary>Bind account and the two search filters for a typed user name (pure – unit tested).</summary>
    public static (string Account, string BindDomain, string SamFilter, string MailFilter) BuildQuery(string userName, string domain)
    {
        var typed = userName.Trim();
        // Legacy binds as username@domain. If a full e-mail/UPN is typed, bind with that UPN as-is.
        var at = typed.IndexOf('@');
        var account = at > 0 ? typed[..at] : typed;
        var bindDomain = at > 0 ? typed[(at + 1)..] : domain;
        var e = Escape(account);
        var sam = $"(&(objectClass=user)(objectCategory=person)(sAMAccountName={e}))";
        var mail = at > 0
            ? $"(&(objectClass=user)(objectCategory=person)(mail={Escape(typed)}))"
            : $"(&(objectClass=user)(objectCategory=person)(mail={e}@*))";
        return (account, bindDomain, sam, mail);
    }

    private (LdapResult, string?) Authenticate(string userName, string password)
    {
        var q = BuildQuery(userName, _opt.Domain);
        var negotiate = !_opt.AuthType.Equals("Basic", StringComparison.OrdinalIgnoreCase);
        try
        {
            using var cn = new LdapConnection(new LdapDirectoryIdentifier(_opt.Server, _opt.Port))
            {
                AuthType = negotiate ? AuthType.Negotiate : AuthType.Basic,
                Timeout = TimeSpan.FromSeconds(_opt.TimeoutSeconds),
            };
            cn.SessionOptions.ProtocolVersion = 3;
            cn.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            if (_opt.UseSsl) cn.SessionOptions.SecureSocketLayer = true;
            if (negotiate && OperatingSystem.IsWindows())
            {
                // AuthenticationTypes.Secure in System.DirectoryServices = Negotiate with signing and sealing.
                cn.SessionOptions.Signing = true;
                cn.SessionOptions.Sealing = true;
            }

            // Exactly as legacy DirectoryEntry(…, username & "@" & domain, password, Secure): bind with the UPN user@domain.
            cn.Bind(new NetworkCredential($"{q.Account}@{q.BindDomain}", password));

            var baseDn = string.IsNullOrWhiteSpace(_opt.SearchBase) ? DefaultNamingContext(cn) : _opt.SearchBase;
            var email = FindMail(cn, baseDn, q.SamFilter) ?? FindMail(cn, baseDn, q.MailFilter);
            if (email is null)
            {
                // Legacy: both searches failed → treated as a failed login.
                logger.LogWarning("LDAP bind succeeded for {User} but no unique account with a mail attribute was found (base {Base})", q.Account, baseDn);
                return (LdapResult.AccountNotFound, null);
            }
            return (LdapResult.Success, email.Trim().ToLowerInvariant());
        }
        catch (LdapException ex) when (ex.ErrorCode == InvalidCredentials)
        {
            // ServerErrorMessage carries the AD sub-code, e.g. "data 52e" (bad password), "data 775" (locked), "data 532" (expired).
            logger.LogWarning("LDAP bind rejected for {User}@{Domain}: {Detail}", q.Account, q.BindDomain, ex.ServerErrorMessage ?? ex.Message);
            return (LdapResult.InvalidCredentials, null);
        }
        catch (LdapException ex)
        {
            logger.LogWarning("LDAP server {Server}:{Port} unavailable (code {Code}): {Message}", _opt.Server, _opt.Port, ex.ErrorCode, ex.Message);
            return (LdapResult.ServerUnavailable, null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "LDAP authentication error for {User}", q.Account);
            return (LdapResult.ServerUnavailable, null);
        }
    }

    private static string DefaultNamingContext(LdapConnection cn)
    {
        var resp = (SearchResponse)cn.SendRequest(new SearchRequest(null, "(objectClass=*)", SearchScope.Base, "defaultNamingContext"));
        var attr = resp.Entries.Count > 0 ? resp.Entries[0].Attributes["defaultNamingContext"] : null;
        return attr is { Count: > 0 } ? attr[0]?.ToString() ?? string.Empty : throw new InvalidOperationException("defaultNamingContext not available – set Ldap:SearchBase");
    }

    private static string? FindMail(LdapConnection cn, string baseDn, string filter)
    {
        var req = new SearchRequest(baseDn, filter, SearchScope.Subtree, "mail") { SizeLimit = 2 };
        SearchResponse resp;
        try { resp = (SearchResponse)cn.SendRequest(req); }
        catch (DirectoryOperationException ex) when (ex.Response?.ResultCode == ResultCode.SizeLimitExceeded) { return null; } // ambiguous

        if (resp.Entries.Count != 1) return null; // none, or ambiguous – never pick another person's mailbox
        var attr = resp.Entries[0].Attributes["mail"];
        return attr is { Count: > 0 } ? attr[0]?.ToString() : null;
    }

    /// <summary>RFC 4515 escaping to prevent LDAP filter injection.</summary>
    public static string Escape(string value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in value)
        {
            sb.Append(c switch
            {
                '\\' => @"\5c", '*' => @"\2a", '(' => @"\28", ')' => @"\29", '\0' => @"\00",
                _ => c.ToString(),
            });
        }
        return sb.ToString();
    }
}
