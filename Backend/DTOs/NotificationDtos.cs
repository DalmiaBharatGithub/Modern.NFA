namespace NFA.Api.DTOs;

/// <summary>
/// Requirement 5 — one activity notification for the signed-in user, derived from NFA_WORKFLOW_AUDIT.
/// Target = page a click opens: APPROVAL | VIEW | EDIT (creator, on Screen) | PEER | SME (review QuestionId; Raised = the user asked for it).
/// </summary>
public sealed record NotificationDto(
    long Id, string DocumentNo, string ProposalText, string Event, string Description,
    string PerformedBy, string Date, string Status, bool Read, bool IsCreator, bool IsApprover,
    string Target, string Screen, int QuestionId, bool Raised);

/// <summary>Body for marking notifications read: specific audit ids, or All.</summary>
public sealed record MarkReadRequest(IReadOnlyList<long>? Ids, bool All);
