namespace NFA.Api.DTOs;

public sealed record UserMasterDto(
    long UserId, long UserCode, string UserName, string Name, string Email, int BusinessId, int OuId, int PrgId,
    int UserType, int Active, int SmeInitiator, int SmeFlag, int UnitUniversalApprover, int UniversalApprover,
    int Designation, DateTime? CreatedOn, string CreatedBy, DateTime? ChangedOn, string ChangedBy,
    string BusinessName, string OuName, string DeptName, string UserTypeName, string DesignationName,
    string StatusText, bool HasSavedCredential, long? ReleaseStrategyId, bool DesignationActive,
    IReadOnlyList<int> LineIds, string LineNames, IReadOnlyList<int> GroupIds, string GroupNames);

public sealed record FormAuthorisationDto(string Form, string Menu, string Description, bool Access);

public sealed record RoutingLevelDto(
    int Level, long ApproverId, string Approver, decimal Amount, string Business, string Ou,
    string PrGroup, string DocTypeName, string BudgetName, bool ApproverActive = true);

public sealed record RoutingDto(long RoutingId, IReadOnlyList<RoutingLevelDto> Levels, int? LineId = null, string Line = "");

public sealed record RoutingCreatedDto(long RoutingId);

/// <summary>Table 1 of the switch-approver dialog: one routing level held by the approver (NR_CODE + NR_LEVEL identify the row).</summary>
public sealed record RestructureRoutingRowDto(
    long RoutingId, int Level, int BusinessId, string Business, string Ou, int PrgCode, string PrGroup,
    string DocTypeName, int BudgetFlag, string BudgetName, decimal Amount);

/// <summary>Table 2 of the switch-approver dialog: one NFA_FOR_APPROVAL row.</summary>
public sealed record RestructureDocumentRowDto(long NfaId, string DocumentNo, DateTime? ReceivedOn, string Status);

public sealed record RestructurePreviewDto(
    long ApproverId, string ApproverName, IReadOnlyList<RestructureRoutingRowDto> Routings, IReadOnlyList<RestructureDocumentRowDto> Documents);
