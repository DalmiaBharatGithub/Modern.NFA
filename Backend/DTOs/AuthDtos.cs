namespace NFA.Api.DTOs;

public sealed record UserProfileDto(
    long UserId, long UserCode, string UserName, string LoginName, string Email,
    int BusinessId, string BusinessName, int OuId, string OuName, int PrgId, string PrgName, string DeptName,
    int UserType, string UserTypeName, string Designation, IReadOnlyList<string> Roles);

public sealed record AuthResultDto(string AccessToken, int ExpiresIn, UserProfileDto User);

public sealed record TokenRefreshDto(string AccessToken, int ExpiresIn);

public sealed record PermissionDto(string FormId, int Access, int Create, int Modify, int Delete, int View, int UserType);
