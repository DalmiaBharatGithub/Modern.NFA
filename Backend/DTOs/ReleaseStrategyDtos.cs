namespace NFA.Api.DTOs;

/// <summary>One NFA_ROUTING row with master names (present configuration or a log row).</summary>
public sealed record RoutingSnapshotRowDto(
    long RoutingId, int Level, long ApproverId, string Approver, decimal Amount,
    int BusinessId, string Business, int OuId, string Ou, int PrgId, string PrGroup, int DocType, string DocTypeName,
    int? LineId, string Line, int Budget, string BudgetName, int Active, bool ApproverActive = true);

/// <summary>A group of NFA_ROUTING_LOGS rows written by one change (same batch, or same time / user for older log rows).</summary>
public sealed record RoutingLogEntryDto(string Key, DateTime? When, string User, string Action, IReadOnlyList<RoutingSnapshotRowDto> Rows);

/// <summary>Routing Logs popup: Present (NFA_ROUTING) and Logs (NFA_ROUTING_LOGS, newest first). Read-only.</summary>
public sealed record RoutingHistoryDto(long RoutingId, IReadOnlyList<RoutingSnapshotRowDto> Present, IReadOnlyList<RoutingLogEntryDto> Logs, string? Note);

/// <summary>Approver offered for a release strategy level (Module 4.2). Kind: OU approver, Unit approver or Universal approver.</summary>
public sealed record RoutingApproverDto(long Value, string Label, string Code, string Name, string Email, int OuId, string Kind);

public sealed record CodeNameDto(long Code, string Name);
public sealed record OuRefDto(long Code, string Name, long BusinessId);
public sealed record LineRefDto(long Code, string Name, long OuId, int Active);
public sealed record ApproverRefDto(long Id, string Code, string Name, string Email, long OuId, bool OuApprover, bool UnitApprover, bool UniversalApprover);

/// <summary>Reference lists for the Excel template (dropdowns / reference sheets).</summary>
public sealed record RoutingTemplateDataDto(
    IReadOnlyList<CodeNameDto> Businesses, IReadOnlyList<OuRefDto> OperatingUnits, IReadOnlyList<CodeNameDto> PrGroups,
    IReadOnlyList<CodeNameDto> DocumentTypes, IReadOnlyList<LineRefDto> Lines, IReadOnlyList<CodeNameDto> Budgets,
    IReadOnlyList<ApproverRefDto> Approvers, bool LineSpecificRouting, int MaxRows);

/// <summary>Excel upload problem: Excel row number, column name and description.</summary>
public sealed record UploadErrorDto(int Row, string Column, string Message);

/// <summary>A release strategy found in the uploaded file (rows grouped by their combination).
/// Action: "New" (new routing ID), "Update" (levels of RoutingId replaced) or "No change" (same as saved).</summary>
public sealed record UploadStrategyDto(
    string Business, string Ou, string PrGroup, string DocumentType, string Line, string Budget,
    IReadOnlyList<int> Rows, IReadOnlyList<UploadLevelDto> Levels, bool Valid, long? RoutingId = null, string Action = "New");

public sealed record UploadLevelDto(int Level, string Approver, decimal Amount);

/// <summary>Validation result (nothing saved) or commit result (CreatedRoutingIds / UpdatedRoutingIds filled).</summary>
public sealed record RoutingUploadResultDto(
    int TotalRows, int ValidStrategies, int InvalidStrategies, IReadOnlyList<UploadStrategyDto> Strategies,
    IReadOnlyList<UploadErrorDto> Errors, IReadOnlyList<long> CreatedRoutingIds, IReadOnlyList<long>? UpdatedRoutingIds = null);

/// <summary>One level of a strategy in the search list (Business + OU search, Excel download in the upload template format).</summary>
public sealed record RoutingListRowDto(
    long RoutingId, int Level, long ApproverId, string ApproverCode, string Approver, decimal Amount,
    int BusinessId, string Business, int OuId, string Ou, int PrgId, string PrGroup, int DocType, string DocTypeName,
    int? LineId, string Line, int Budget, string BudgetName, bool ApproverActive = true);
