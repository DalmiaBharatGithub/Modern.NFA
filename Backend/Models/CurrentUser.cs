namespace NFA.Api.Models;

/// <summary>Authenticated NFA user (replaces the legacy "nfa_userInfo" cookie). Built from JWT claims.</summary>
public sealed record CurrentUser(
    long UserId, long UserCode, string UserName, string LoginName, string Email,
    int BusinessId, int OuId, int PrgId, int UserType,
    string BusinessName, string OuName, string PrgName, string DeptName, string UserTypeName);

/// <summary>Custom JWT claim names.</summary>
public static class NfaClaims
{
    public const string UserId = "uid";
    public const string UserCode = "ucode";
    public const string LoginName = "login";
    public const string BusinessId = "bus";
    public const string OuId = "ou";
    public const string PrgId = "prg";
    public const string UserType = "utype";
    public const string BusinessName = "bus_nm";
    public const string OuName = "ou_nm";
    public const string PrgName = "prg_nm";
    public const string DeptName = "dept_nm";
    public const string UserTypeName = "utype_nm";
    public const string AuthMethod = "amr_nfa";
}
