namespace NFA.Api.DTOs;

public sealed record DashboardSummaryDto(
    int PendingWithMe, int MyDrafts, int UnderApproval, int ApprovedThisFy, int Rejected,
    int OpenPeerReviews, decimal ApprovedValueLacs, decimal AvgApprovalDays);

public sealed record PendingByTypeDto(string Type, int Count);

/// <summary>One consolidated pending action for the logged-in user (Requirement 3 dashboard task list).
/// Kind drives where the row navigates: APPROVAL / RETURN_CREATOR -> NFA Approval or the edit screen,
/// PEER -> Peer Review.</summary>
public sealed record PendingTaskDto(
    string DocumentNo, string ProposalText, string CurrentStatus, string RequiredAction,
    DateTime? ReceivedDate, int PendingDays, string Kind, long RefId);

public sealed record TrendPointDto(string Month, int Submitted, int Approved);
