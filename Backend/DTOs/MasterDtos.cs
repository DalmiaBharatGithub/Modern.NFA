namespace NFA.Api.DTOs;

/// <summary>Dropdown option of a master that can be disabled (1 = active, 2 = inactive). Inactive options are shown only for existing values.</summary>
public sealed record MasterOptionDto(object Value, string Label, int Active, int? OuId = null);

/// <summary>Master Maintenance – designation (NFA_DESIGNATION).</summary>
public sealed record DesignationDto(int Code, string Description, int Active, int Users);

/// <summary>Master Maintenance – line (NFA_LINE_MASTER) of an operating unit.</summary>
public sealed record LineDto(int Code, int OuId, string OuName, string Description, int Active, int Users, int Routings,
    DateTime? CreatedOn, string CreatedBy, DateTime? ChangedOn, string ChangedBy);

/// <summary>User group (NFA_GROUP).</summary>
public sealed record GroupDto(int Code, string Name, string Description, int Active, bool System, int Members, int Forms, IReadOnlyList<string> RestrictedForms);

public sealed record GroupMemberDto(long UserId, long UserCode, string Name, string Email, string Status);

/// <summary>Form allocation of a group: Granted = NGA_ACCESS 1; Restricted = only this group's members may open the form.</summary>
public sealed record GroupFormDto(string Form, string Menu, string Description, bool Granted, bool Restricted);

/// <summary>
/// Authorisation screen row for one user and form.
/// Individual: 0 = inherit (no row), 1 = granted, 2 = denied. Effective = final decision; Reason explains it.
/// Fixed = decided by a rule or the user's role, the individual setting has no influence. MainMenu groups the rows; FromRules = custom rules;
/// Parent = form whose setting applies while this one has none; Button = button of the NFA Approval cards.
/// </summary>
public sealed record UserAuthorisationDto(string Form, string Menu, string Description, int Individual,
    IReadOnlyList<string> FromGroups, string? RestrictedTo, bool Effective, string Reason,
    bool Fixed = false, string MainMenu = "", string? FromRules = null, string? Parent = null, bool Button = false);

/// <summary>Approver flags on NFA_USER_MASTER, managed from the Authorisations screen (1 = yes, 2 = no).</summary>
public sealed record ApproverFlagsDto(int SmeInitiator, int SmeFlag, int UnitUniversalApprover, int UniversalApprover, int? UserType = null, int? SuperUser = null);

/// <summary>An approver about to separate (employee_master.last_working_date) who still has pending documents.</summary>
public sealed record SeparatingApproverDto(long UserId, long UserCode, string Name, string Mail,
    string LastWorkingDate, int DaysLeft, bool Separated, int PendingCount, IReadOnlyList<string> PendingDocs);

/// <summary>HR4U Excel export: column names and rows (values as text, same order as columns).</summary>
public sealed record Hr4uExportDto(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows, bool FromLocalCopy, int Skipped, int Excluded = 0);
