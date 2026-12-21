namespace NFA.Api.DTOs;

/// <summary>Requirement 5 — one activity notification for the signed-in user, derived from NFA_WORKFLOW_AUDIT.</summary>
public sealed record NotificationDto(
    long Id, string DocumentNo, string ProposalText, string Event, string Description,
    string PerformedBy, string Date, string Status, bool Read);

/// <summary>Body for marking notifications read: specific audit ids, or All.</summary>
public sealed record MarkReadRequest(IReadOnlyList<long>? Ids, bool All);
