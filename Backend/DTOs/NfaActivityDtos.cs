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

/// <summary>
/// One step of the Return Log (NFA_RETURN_LOG). Action: RETURN | RESUBMIT | REPLY. For RESUBMIT, To = InitialApprover (receives the document)
/// and Skipped = approvers bypassed on the way back.
/// </summary>
public sealed record ReturnLogDto(long Id, int Cycle, string Action, string By, int? ByLevel, string? To, string Remark,
    string? InitialApprover, string? Skipped, string Date);

/// <summary>Everything the Activity Log / Workflow History tab needs for a single document.</summary>
public sealed record DocumentActivityDto(
    IReadOnlyList<WorkflowEventDto> Events,
    IReadOnlyList<ReturnEntryDto> Returns);

/// <summary>Return chain for the reply / re-approve window: who asked the user what, and the approvers waiting for an answer (first = started it).</summary>
public sealed record ReturnChainDto(string ReturnedBy, string Question, IReadOnlyList<ReturnStepDto> Steps);

/// <summary>One open return. IsDefault = initial return approver, who receives the document unless another one is chosen.</summary>
public sealed record ReturnStepDto(long ApproverId, string Name, int Level, string ReturnedTo, string Remark, string Date, bool IsDefault);
