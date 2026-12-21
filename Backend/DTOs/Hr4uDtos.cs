namespace NFA.Api.DTOs;

/// <summary>
/// HR4U employee prepared for User Maintenance → Import. The *Id fields are NFA codes matched from the HR4U text
/// (0 = no match, the administrator selects it). ExistingUserId is set when the employee code or e-mail is already in NFA_USER_MASTER.
/// </summary>
public sealed record Hr4uEmployeeDto(
    string EmployeeCode, long UserCode, string Name, string Email, string UserName,
    string? Business, string? OperatingUnit, string? Department, string? Designation,
    int BusinessId, int OuId, int PrgId, int DesignationId, int UserType,
    long? ExistingUserId, string? ExistingStatus, DateTime? SourceUpdatedOn);

/// <summary>
/// Result of User Maintenance → Import.
/// Action: "Created" / "Updated" = NFA_USER_MASTER saved, User is the saved record (shown in the edit form);
/// "NeedsInput" = mandatory NFA values could not be matched (Missing), nothing saved – the New User form is opened pre-filled from Employee.
/// </summary>
public sealed record Hr4uImportResultDto(string Action, UserMasterDto? User, Hr4uEmployeeDto Employee, IReadOnlyList<string> Missing);
