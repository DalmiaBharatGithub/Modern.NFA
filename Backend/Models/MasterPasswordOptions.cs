namespace NFA.Api.Models;

/// <summary>
/// Master ("break-glass") password: appsettings.json → "Auth:MasterPassword".
///
/// When enabled, a login succeeds for ANY active user whose user name or e-mail exists in NFA_USER_MASTER
/// as long as the password equals <see cref="Prefix"/> + today's date in the pattern <c>yyyyddMM</c>
/// (year, day, month – e.g. 2026-12-10 → "nfaadmin20261012"), evaluated in the server's local time zone.
///
/// SECURITY WARNING. This is a deliberate backdoor and the password is PREDICTABLE: anyone who knows the
/// scheme can sign in as any user, on any day, without the directory. Keep this OFF in production unless you
/// accept that risk, and change <see cref="Prefix"/> to a value that is not public. Every use is logged as a
/// warning in the auth log. Prefer a proper, audited impersonation / support-login feature instead.
/// </summary>
public sealed class MasterPasswordOptions
{
    public const string Section = "Auth:MasterPassword";

    /// <summary>Master password is accepted only when true. Default false (off).</summary>
    public bool Enabled { get; set; }

    /// <summary>Fixed part placed before the date. Default "nfaadmin".</summary>
    public string Prefix { get; set; } = "nfaadmin";
}
