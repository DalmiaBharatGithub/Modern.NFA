using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>
/// Compose / commercial NFA form (F1311461518131, packingBag, fuelproc, commercialService, CommercialRawMaterial).
/// Property names match the React form; each maps to an NFA_DOCUMENT_TRN field (see NfaFieldMap).
/// </summary>
public class NfaSaveRequest
{
    [Required] public string Screen { get; set; } = string.Empty;
    public string? DocumentNo { get; set; }
    public int DocType { get; set; }
    public int Budget { get; set; } = 1;
    [StringLength(150)] public string? Title { get; set; }
    [StringLength(150)] public string? Subject { get; set; }
    public string? Cost { get; set; }
    [StringLength(200)] public string? LinkedProposal { get; set; }
    public string? BudgetDetails { get; set; }
    public string? Objective { get; set; }
    public string? BusinessChallenge { get; set; }
    public string? Proposal { get; set; }
    public string? RequiredApproval { get; set; }
    public string? Consequences { get; set; }
    public string? TotalGain { get; set; }
    public string? GainType { get; set; }
    public string? GainTerm { get; set; }
    public string? ClinkerGain { get; set; }
    public string? CementGain { get; set; }
    public string? CapexRoiGain { get; set; }
    public string? TotalLoss { get; set; }
    public string? LossType { get; set; }
    public string? LossTerm { get; set; }
    public string? ClinkerLoss { get; set; }
    public string? CementLoss { get; set; }
    public string? LossReversible { get; set; }
    public string? TimelineYear { get; set; }
    public string? TimelineMonth { get; set; }
    public string? TimelineDays { get; set; }
    public string? CapexRoiLoss { get; set; }
    [StringLength(200)] public string? AttachmentDescription { get; set; }
    public string? Description { get; set; }
    public string? PriceIncrease { get; set; }
    public List<int> SelectedOUs { get; set; } = [];
    public int? Department { get; set; }
    /// <summary>NDM_GL_FLAG (legacy hidGainLoss).</summary>
    public int GainFlag { get; set; }
}

/// <summary>Re-submit of a returned NFA with the initiator's reply (reply_DIVCP / Return_Process_Approval).</summary>
public sealed class NfaResubmitRequest : NfaSaveRequest
{
    [Required(ErrorMessage = "Please put your comments here and try again.")]
    public string ReplyText { get; set; } = string.Empty;
    /// <summary>Approver of the return chain who receives the document; empty = the approver who started the chain.</summary>
    public long? ResubmitToId { get; set; }
}

/// <summary>Approval matrix row (legacy createJSON(): { ID, LVL, DOC }).</summary>
public sealed class CustomApproverItem
{
    public long Id { get; set; }
    public int Lvl { get; set; }
    public int Doc { get; set; }
}

public sealed class RoutingPreviewQuery
{
    public int DocType { get; set; }
    public int Budget { get; set; } = 1;
    public string? Cost { get; set; }
    public string? Ou { get; set; }
    public int? Prg { get; set; }
    public string? Screen { get; set; }
    /// <summary>When set, the Release Strategy ID is read from the document (NDM_RELSTR_ID) rather than the draft allocation.</summary>
    public string? DocumentNo { get; set; }
}

/// <summary>Re-approve by an approver to whom the NFA was returned. Fields that are not sent stay as they are.</summary>
public sealed class ReApproveRequest : NfaSaveRequest
{
    [Required(ErrorMessage = "Please enter a proper reply and try again.")]
    public string ReplyText { get; set; } = string.Empty;
    /// <summary>Approver of the return chain who receives the document; empty = the approver who started the chain.</summary>
    public long? ResubmitToId { get; set; }
}
