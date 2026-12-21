namespace NFA.Api.DTOs;

/// <summary>One immutable workflow event (NFA_WORKFLOW_AUDIT) shown in the Activity Log tab.</summary>
public sealed record WorkflowEventDto(
    long Code,
    string Event,
    string Description,
    string? PerformedBy,
    string? FromName,
    string? ToName,
    string? PrevStatus,
    string? NewStatus,
    string? Remarks,
    string? Stage,
    long? ReturnEntryId,
    string Date);

/// <summary>A return entry (NFA_ACTION_APPROVERS) with its Active/Closed status and closure message.</summary>
public sealed record ReturnEntryDto(
    long Code,
    string? ReturnedBy,
    string? ReturnedTo,
    string? Remark,
    string Status,            // ACTIVE | CLOSED
    string? CreatedOn,
    string? ClosedOn,
    string? ClosureMessage);

/// <summary>Everything the Activity Log / Workflow History tab needs for a single document.</summary>
public sealed record DocumentActivityDto(
    IReadOnlyList<WorkflowEventDto> Events,
    IReadOnlyList<ReturnEntryDto> Returns);
