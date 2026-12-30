namespace NFA.Api.DTOs;

public sealed record UserProfileDto(
    long UserId, long UserCode, string UserName, string LoginName, string Email,
    int BusinessId, string BusinessName, int OuId, string OuName, int PrgId, string PrgName, string DeptName,
    int UserType, string UserTypeName, string Designation, IReadOnlyList<string> Roles)
{
    /// <summary>dbo.employee_master.job; empty when HR4U has no job for the employee.</summary>
    public string Job { get; init; } = string.Empty;
}

public sealed record AuthResultDto(string AccessToken, int ExpiresIn, UserProfileDto User);

/// <summary>Public settings of the Microsoft sign-in for the website and the Android app. No secrets: both are public clients (PKCE).</summary>
public sealed record SsoConfigDto(bool Enabled, string Authority, string TenantId, string ClientId, string MobileRedirectUri);

public sealed record TokenRefreshDto(string AccessToken, int ExpiresIn);

public sealed record PermissionDto(string FormId, int Access, int Create, int Modify, int Delete, int View, int UserType);
