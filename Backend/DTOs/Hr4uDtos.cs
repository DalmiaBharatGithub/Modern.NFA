namespace NFA.Api.DTOs;

/// <summary>
/// HR4U employee prepared for User Maintenance → Import. The *Id fields are NFA codes matched from the HR4U text
/// (0 = no match, the administrator selects it). ExistingUserId is set when the employee code or e-mail is already in NFA_USER_MASTER.
/// </summary>
/// <param name="NotMatched">HR4U texts without an NFA code, each with the reason; an import does not change these fields.</param>
public sealed record Hr4uEmployeeDto(
    string EmployeeCode, long UserCode, string Name, string Email, string UserName,
    string? Business, string? OperatingUnit, string? Department, string? Designation,
    int BusinessId, int OuId, int PrgId, int DesignationId, int UserType,
    long? ExistingUserId, string? ExistingStatus, DateTime? SourceUpdatedOn, string? Line = null, int LineId = 0, IReadOnlyList<string>? NotMatched = null);

/// <summary>One check of "Why is this employee missing?".</summary>
/// <param name="State">ok, problem or info.</param>
public sealed record Hr4uTraceStepDto(string Title, string State, string Detail);

/// <summary>Error file of an HR4U synchronisation.</summary>
public sealed record Hr4uIssueFileDto(string Name, DateTime CreatedOn, int Issues);

/// <summary>
/// Result of User Maintenance → Import.
/// Action: "Created" / "Updated" = NFA_USER_MASTER saved, User is the saved record (shown in the edit form);
/// "NeedsInput" = mandatory NFA values could not be matched (Missing), nothing saved – the New User form is opened pre-filled from Employee.
/// </summary>
public sealed record Hr4uImportResultDto(string Action, UserMasterDto? User, Hr4uEmployeeDto Employee, IReadOnlyList<string> Missing);

/// <param name="CreatedOnKnown">false = HR4U has no creation date, only the change date was used.</param>
/// <param name="Truncated">More rows exist than can be shown; choose a shorter period.</param>
public sealed record Hr4uPeriodReportDto(IReadOnlyList<Hr4uPeriodRowDto> Rows, bool CreatedOnKnown, bool ModifiedOnKnown, bool Truncated);

/// <param name="State">MISSING = not in NFA_USER_MASTER, INACTIVE = NFA user is inactive, PRESENT.</param>
/// <param name="HasLeft">The last working date is before today; the last day itself still counts as working.</param>
/// <param name="Blocked">Why the employee cannot be imported (inactive, other e-mail domain, no number in the code); null = can be imported.</param>
public sealed record Hr4uPeriodRowDto(Hr4uEmployeeDto Employee, string? Status, DateTime? CreatedOn, DateTime? ModifiedOn, string State, string? Blocked, DateTime? LastWorkingDate = null, bool HasLeft = false);

/// <param name="Result">Created, Updated, NeedsInput (Employee holds the known values) or Failed.</param>
public sealed record Hr4uListImportDto(string EmployeeCode, string Result, string Message, Hr4uEmployeeDto? Employee = null);

/// <summary>One line of the HR4U discrepancy report.</summary>
public sealed record Hr4uDiscrepancyDto(DateTime RunOn, string EmployeeCode, string Name, string Email, string OuName, string Hr4uUnit, string Department, string Result, string Field, string Value, string Problem);
