namespace NFA.Api.DTOs;

public sealed record ApprovalItemDto(
    long NfaId, string DocumentNo, int DocType, string DocTypeName, int Status, string Bucket,
    decimal Cost, string Title, string ProposalText, string FinancialYear, DateTime? CreatedOn, DateTime? ReceivedOn,
    string Owner, string Business, int BusinessId, int OuCode, string OuName, int DeptCode, string DeptName,
    int WithYouDays, int Attachments, bool HrRepresentation, bool SmeInitiator, bool TsmEnabled,
    string Initials, int ChangeMode, string SlaText, string Quantity, string NfaTypeName);

public sealed record VendorAddressDto(
    string Vendor, string Address1, string Address2, string City, string District, string State,
    string Pincode, string Email, string Mobile);

public sealed record PeerReviewDto(
    long Code, string DocumentNo, int QuestionId, string Proposal, string Initiator, DateTime? InitiatedOn,
    string InitiatorComment, string Reviewer, DateTime? ReviewedOn, string ReviewerComment, int TaskStatus,
    int DocStatus, DateTime? CreatedOn, string CreatedBy, int Kind);

public sealed record CanReplyDto(bool Allowed, string Reason);

public sealed record LogUserContextDto(int UserType, int UnitApprover, int UniversalApprover, int OuId, int DeptId, string DefaultFY)
{
    /// <summary>Built-in rules that are inactive (RULE_05, 06, 07, 09 decide which documents are listed).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlySet<string> RulesOff { get; init; } = new HashSet<string>();
}

public sealed record LogRowDto(
    string DocumentNo, string Title, string FinancialYear, DateTime? CreatedOn, string OuName, string DeptName,
    string NfaTypeName, string DocTypeName, string BudgetName, decimal Cost, string Owner, int Status,
    string StatusText, int Attachments, string Initials, DateTime? CreationDate = null);

/// One approval stage of a document (for the Status Summary detail timeline, "O-O-O-O" holding days).
public sealed record ReportStageDto(
    string DocumentNo, int Level, string Approver, DateTime? ReceivedOn, DateTime? ActionedOn, int HoldingDays, int Flag);

/// <summary>Requirement 6 — filters for the Activity Log Report.</summary>
public sealed record ActivityLogFilter(
    string? DocumentNo, int? OperatingUnit, string? ActivityType, long? UserId, string? FromDate, string? ToDate, string? Status);

/// <summary>Requirement 6 — one row of the Activity Log Report (chronological, consolidated per document).</summary>
public sealed record ActivityLogRowDto(
    string DocumentNo, string ProposalText, string Event, string Description, string PerformedBy,
    string? FromUser, string? ToUser, string Date, string Status, string OuName);
