namespace NFA.Api.Models;

/// <summary>
/// "Break-glass" password (prefix + date) that signs in as any active user without the directory. The scheme is predictable, so it is a
/// backdoor for whoever knows the prefix. It is off unless the settings switch it on; a server needs a private prefix of at least 12
/// characters, a developer machine accepts any prefix. Never put the prefix in a file under source control. Program.cs logs its state at every start; every use is logged.
/// </summary>
public sealed class MasterPasswordOptions
{
    public const string Section = "Auth:MasterPassword";

    /// <summary>Master password is accepted only when true. Default false (off).</summary>
    public bool Enabled { get; set; }

    /// <summary>Fixed part placed before the date; empty = master password not available.</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>
    /// Shortest prefix that is accepted. Set by Program.cs, not by configuration: 1 on a developer machine (Development), 12 on every server,
    /// because a short, known prefix there would let anybody sign in as any user.
    /// </summary>
    public int MinPrefixLength { get; set; } = ServerMinPrefixLength;
    public const int ServerMinPrefixLength = 12;

    /// <summary>true when a password can be formed: switched on, with a prefix that is long enough.</summary>
    public bool Usable => Enabled && !string.IsNullOrWhiteSpace(Prefix) && Prefix.Length >= MinPrefixLength;
}
