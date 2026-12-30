namespace NFA.Api.DTOs;

public sealed record UserMasterDto(
    long UserId, long UserCode, string UserName, string Name, string Email, int BusinessId, int OuId, int PrgId,
    int UserType, int Active, int SmeInitiator, int SmeFlag, int UnitUniversalApprover, int UniversalApprover,
    int Designation, DateTime? CreatedOn, string CreatedBy, DateTime? ChangedOn, string ChangedBy,
    string BusinessName, string OuName, string DeptName, string UserTypeName, string DesignationName,
    string StatusText, bool HasSavedCredential, long? ReleaseStrategyId, bool DesignationActive,
    IReadOnlyList<int> LineIds, string LineNames, IReadOnlyList<int> GroupIds, string GroupNames, int SuperUser = 2);

public sealed record FormAuthorisationDto(string Form, string Menu, string Description, bool Access);

public sealed record RoutingLevelDto(
    int Level, long ApproverId, string Approver, decimal Amount, string Business, string Ou,
    string PrGroup, string DocTypeName, string BudgetName, bool ApproverActive = true);

public sealed record RoutingDto(long RoutingId, IReadOnlyList<RoutingLevelDto> Levels, int? LineId = null, string Line = "");

public sealed record RoutingCreatedDto(long RoutingId);

/// <summary>Table 1 of the switch-approver dialog: one routing level held by the approver (NR_CODE + NR_LEVEL identify the row).</summary>
public sealed record RestructureRoutingRowDto(
    long RoutingId, int Level, int BusinessId, string Business, string Ou, int PrgCode, string PrGroup,
    string DocTypeName, int BudgetFlag, string BudgetName, decimal Amount, int OuId = 0, int DocType = 0, int LineId = 0, string Line = "", bool IsDoa = false);

/// <summary>Table 2 of the switch-approver dialog: one NFA_FOR_APPROVAL row.</summary>
public sealed record RestructureDocumentRowDto(long NfaId, string DocumentNo, DateTime? ReceivedOn, string Status, bool Pending = false, int Level = 0,
    int OuId = 0, string Ou = "", int PrgCode = 0, string PrGroup = "", int DocType = 0, string DocTypeName = "", int BudgetFlag = 0, string BudgetName = "", int LineId = 0, string Line = "");

/// <summary>Filter value of Switch Approver. OuId: unit of a line. IsDoa: DoA limits apply to the document type.</summary>
public sealed record SwitchFilterDto(int Value, string Label, int OuId = 0, bool IsDoa = false);

/// <summary>One person in the list boxes of Switch Approver. Kind: Universal / Unit / OU approver, empty = no approver (any more). StrategyOus: units with an active release strategy of this person.</summary>
public sealed record SwitchApproverDto(long Value, string Code, string Name, string Email, int OuId, string Ou, string Kind, bool Active, bool Pending, IReadOnlyList<int> StrategyOus);

/// <summary>Filters of Switch Approver, limited to the units of the user. Administrator: the user may change approvers of created NFAs.</summary>
public sealed record SwitchOptionsDto(bool Administrator, IReadOnlyList<SwitchFilterDto> Ous, IReadOnlyList<SwitchFilterDto> Departments,
    IReadOnlyList<SwitchFilterDto> Lines, IReadOnlyList<SwitchFilterDto> DocTypes, IReadOnlyList<SwitchFilterDto> Plans);

/// <summary>Approver level of a submitted NFA. Status: APPROVED | PENDING | NOT_REACHED | RETURNED (waits for the answer) | CLOSED.</summary>
public sealed record NfaApproverRowDto(long NfaId, int Level, long ApproverId, string Approver, string Email, bool Active, string Status, bool CanChange);
public sealed record NfaApproversDto(string DocumentNo, string ProposalText, string Creator, int OuId, string Message, IReadOnlyList<NfaApproverRowDto> Rows);

public sealed record RestructurePreviewDto(
    long ApproverId, string ApproverName, IReadOnlyList<RestructureRoutingRowDto> Routings, IReadOnlyList<RestructureDocumentRowDto> Documents);
