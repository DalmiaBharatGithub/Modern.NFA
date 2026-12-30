using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

public sealed class ApprovalSearchQuery
{
    /// <summary>PENDING | APPROVED | REJECTED | SEARCH</summary>
    public string Bucket { get; set; } = "PENDING";
    public string? FinancialYear { get; set; }
    public int? Month { get; set; }
    public int? NfaType { get; set; }
    public int? DocumentType { get; set; }
    public int? OperatingUnit { get; set; }
    public int? Department { get; set; }
    public string? DocumentNo { get; set; }
    public string? Proposal { get; set; }
}

public sealed class ApprovalActionRequest
{
    [Required] public string DocumentNo { get; set; } = string.Empty;
    [StringLength(1000)] public string? Remarks { get; set; }
    public long? ReturnToUserId { get; set; }
}

public sealed class ForwardRequest
{
    [Required, MinLength(1, ErrorMessage = "Please select at least one approver and try again.")]
    public List<CustomApproverItem> Approvers { get; set; } = [];
}

public sealed class CollaborationRequest
{
    [Required] public string DocumentNo { get; set; } = string.Empty;
    [Required, MinLength(1, ErrorMessage = "Please select one/more receipent(s) and try again.")]
    public List<long> UserIds { get; set; } = [];
    [Required(ErrorMessage = "Please put your comments and try again."), StringLength(1000)]
    public string Remark { get; set; } = string.Empty;
    /// <summary>Collaboration | SME</summary>
    public string Kind { get; set; } = "Collaboration";
}

public sealed class VendorAddressPayload
{
    [Required(ErrorMessage = "Please check vendor name and try again."), StringLength(150)] public string Vendor { get; set; } = string.Empty;
    [Required(ErrorMessage = "Please check vendor address and try again."), StringLength(200)] public string Address1 { get; set; } = string.Empty;
    [StringLength(200)] public string? Address2 { get; set; }
    [Required(ErrorMessage = "Please check vendor city and try again."), StringLength(100)] public string City { get; set; } = string.Empty;
    [StringLength(100)] public string? District { get; set; }
    [StringLength(100)] public string? State { get; set; }
    [Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Please check pincode and try again.")] public string Pincode { get; set; } = string.Empty;
    [EmailAddress(ErrorMessage = "Please check e-mail address and try again.")] public string? Email { get; set; }
    [RegularExpression(@"^\d{10}$", ErrorMessage = "Please check mobile number and try again.")] public string? Mobile { get; set; }
}

public sealed class PeerReplyRequest
{
    [Required(ErrorMessage = "Please put your comments here and try again."), StringLength(8000)]
    public string Comment { get; set; } = string.Empty;
}

public sealed class PeerReviewQuery
{
    /// <summary>9 = all, 1 = answered, 0 = unanswered, 2 = pre-closed</summary>
    public int Status { get; set; } = 9;
    /// <summary>null = all, 0 = Peer / Collaboration only, 1 = SME Review only.</summary>
    public int? Kind { get; set; }
    /// <summary>true = reviews the user asked for (with the answers); false = reviews addressed to the user.</summary>
    public bool Raised { get; set; }
    /// <summary>One review of a document (notification link).</summary>
    public int? QuestionId { get; set; }
    public string? DocumentNo { get; set; }
    public string? Proposal { get; set; }
    public string? FinancialYear { get; set; }
    public int? NfaType { get; set; }
    public int? DocumentType { get; set; }
    public int? OperatingUnit { get; set; }
    public int? Department { get; set; }
}

/// <summary>NFA log search (legacy controlProperty payload of logs.aspx).</summary>
public sealed class LogSearchRequest
{
    /// <summary>Screen that asks: FIND (default) | REPORT | DASHBOARD. Selects the permission and the ACCESS_MGMT_TABLE column.</summary>
    [StringLength(20)] public string? Area { get; set; }
    [StringLength(500)] public string? DocumentNos { get; set; }
    [StringLength(200)] public string? Proposal { get; set; }
    public List<int> DateType { get; set; } = [];
    public string? FromDate { get; set; }
    public string? ToDate { get; set; }
    public string? CostFrom { get; set; }
    public string? CostTo { get; set; }
    public List<string> FinancialYears { get; set; } = [];
    public List<int> Months { get; set; } = [];
    public List<int> NfaTypes { get; set; } = [];
    public List<int> DocumentTypes { get; set; } = [];
    public List<int> Statuses { get; set; } = [];
    public List<int> Plants { get; set; } = [];
    public List<int> Departments { get; set; } = [];
    public List<long> Creators { get; set; } = [];
    public List<long> Approvers { get; set; } = [];
    public List<long> Collaborators { get; set; } = [];
    public List<long> Reviewers { get; set; } = [];
}
