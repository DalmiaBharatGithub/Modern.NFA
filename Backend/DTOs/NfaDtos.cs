namespace NFA.Api.DTOs;

public sealed record NfaListItemDto(
    string DocumentNo, long DocumentId, int DocType, string DocTypeName, int Status, int ReturnStatus,
    decimal Cost, string Title, DateTime? CreatedOn, string StatusText, string InitiatorText,
    string FinancialYear, string Owner);

/// <summary>Editable form values (React keys) rebuilt from NFA_DOCUMENT_TRN.</summary>
public sealed class NfaFormDto
{
    public string Title { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Cost { get; set; } = string.Empty;
    public string DocType { get; set; } = string.Empty;
    public string Budget { get; set; } = "1";
    public string LinkedProposal { get; set; } = string.Empty;
    public string BudgetDetails { get; set; } = string.Empty;
    public string Objective { get; set; } = string.Empty;
    public string BusinessChallenge { get; set; } = string.Empty;
    public string Proposal { get; set; } = string.Empty;
    public string RequiredApproval { get; set; } = string.Empty;
    public string Consequences { get; set; } = string.Empty;
    public string TotalGain { get; set; } = string.Empty;
    public string GainType { get; set; } = string.Empty;
    public string GainTerm { get; set; } = string.Empty;
    public string ClinkerGain { get; set; } = string.Empty;
    public string CementGain { get; set; } = string.Empty;
    public string CapexRoiGain { get; set; } = string.Empty;
    public string TotalLoss { get; set; } = string.Empty;
    public string LossType { get; set; } = string.Empty;
    public string LossTerm { get; set; } = string.Empty;
    public string ClinkerLoss { get; set; } = string.Empty;
    public string CementLoss { get; set; } = string.Empty;
    public string LossReversible { get; set; } = string.Empty;
    public string TimelineYear { get; set; } = string.Empty;
    public string TimelineMonth { get; set; } = string.Empty;
    public string TimelineDays { get; set; } = string.Empty;
    public string CapexRoiLoss { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string PriceIncrease { get; set; } = string.Empty;
    public List<int> SelectedOUs { get; set; } = [];
    public int? Department { get; set; }
}

public sealed record NfaDetailDto(
    string DocumentNo, int Status, int ReturnStatus, int DocType, string DocTypeName, DateTime? CreatedOn,
    string Owner, string InitiatorText, string FinalDeleteDate, NfaFormDto Form);

public sealed record SaveResultDto(string DocumentNo, int Status, string Message);

public sealed record ApprovalLevelDto(
    int Level, long Id, string Code, string Approver, decimal? DoaAmount, string CreatedOn,
    string Status, string? ReceivedOn, string? ActionOn, string? Comments,
    int ActionFlag = 0, int ChangeMode = 0, int? AgeDays = null);

/// <summary>Body for sending an approval reminder to a specific approver.</summary>
public sealed record RemindRequest(long ApproverId);

/// <param name="Reason">Why a strategy that is allocated to the user is not used.</param>
/// <summary>Release strategy ID (NR_CODE), its highest DoA amount in Lacs, and whether the document type is DoA-governed (NDT_DOA_FLAG = 1).</summary>
public sealed record RoutingInfoDto(long? RoutingId, decimal? MaxAmount, bool IsDoa, bool Allocated = true, string? Reason = null);

/// <summary>Body for the "request allocation" envelope action (release strategy present but not allocated).</summary>
public sealed record RequestAllocationDto(long StrategyId, int DocType, int Budget);

public sealed record ThreadDto(string? InitiatedOn, string InitiatedBy, string Comment, string? RepliedOn, string? RepliedBy, string? Reply);

public sealed record CandidateDto(long Id, string Name, string Code, string Designation);

public sealed record ReportDto(string DocumentNo, string Title, IReadOnlyList<string[]> Sections, string Body,
    IReadOnlyDictionary<string, string>? Fields = null);

/// <summary>Requirement 4 — request to validate a clarification response before it is submitted.</summary>
public sealed record ClarificationValidationRequest(string QuestionText, string ResponseText);

/// <summary>Requirement 4 — AI/heuristic assessment of a clarification response. Status is one of
/// "Complete", "Partially Complete" or "Incomplete". Advisory only; it never changes the user's text or
/// the approval outcome.</summary>
public sealed record ClarificationValidationDto(
    string Status, string Category, IReadOnlyList<string> Missing, string Suggestion, string Explanation, bool LlmUsed);

public sealed record AttachmentDto(
    long Id, string DocumentNo, int Serial, string Description, string FileName, string FileType,
    string CreatedBy, DateTime? CreatedOn, decimal SizeMb, string Kind);
