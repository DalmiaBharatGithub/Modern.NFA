using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>mentuser.aspx create / edit. On update only the legacy-updatable fields are applied.</summary>
public sealed class UserMasterRequest
{
    public long UserCode { get; set; }
    [StringLength(60)] public string? UserName { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    [StringLength(150)] public string? Email { get; set; }
    public int BusinessId { get; set; }
    public int OuId { get; set; }
    public int PrgId { get; set; }
    public int Designation { get; set; }
    public int SmeInitiator { get; set; } = 2;
    public int SmeFlag { get; set; } = 2;
    public int UnitUniversalApprover { get; set; } = 2;
    public int UniversalApprover { get; set; } = 2;
    public int Active { get; set; } = 2;
    public int UserType { get; set; }
    /// <summary>NUM_RELEASE_STRATEGY_ID = active NFA_ROUTING.NR_CODE (optional).</summary>
    public long? ReleaseStrategyId { get; set; }
    /// <summary>Lines of the user's OU (NFA_USER_LINES). On update null = keep the current lines.</summary>
    [MaxLength(200)] public List<int>? LineIds { get; set; }
    /// <summary>Groups (NFA_USER_GROUP). On update null = keep the current groups.</summary>
    [MaxLength(100)] public List<int>? GroupIds { get; set; }
}

public sealed class FormAuthorisationItem
{
    [Required] public string Form { get; set; } = string.Empty;
    public bool Access { get; set; }
}

public class RoutingKey
{
    public int BusinessId { get; set; }
    public int OuId { get; set; }
    public int PrgId { get; set; }
    public int DocType { get; set; }
    public int Budget { get; set; }
    /// <summary>NFA_LINE_MASTER.NLM_CODE of the OU; null / 0 = no line.</summary>
    public int? LineId { get; set; }
}

public sealed class RoutingLevelItem
{
    public int Level { get; set; }
    public long ApproverId { get; set; }
    public decimal Amount { get; set; }
}

public sealed class RoutingCreateRequest : RoutingKey
{
    [Required, MinLength(1, ErrorMessage = "Please add at least one approval level and try again.")]
    public List<RoutingLevelItem> Levels { get; set; } = [];
}

/// <summary>
/// Switch approver (routing.aspx swApprover modal). Activity: 1 = swap, 2 = add after, 3 = add before, 4 = remove.
/// Swap: PresentEmail = present approver, OtherEmail = new approver. Add: PresentEmail = approver to add, OtherEmail = preceding (after) / succeeding (before) approver.
/// Remove: PresentEmail = approver to remove.
/// </summary>
public class RestructureRequest
{
    [Range(1, 4, ErrorMessage = "Please select a action and try again")] public int Activity { get; set; }
    [Required, EmailAddress] public string PresentEmail { get; set; } = string.Empty;
    public string? OtherEmail { get; set; }
}

/// <summary>One selected row of table 1 (NFA_ROUTING level).</summary>
public sealed class RestructureRoutingRef
{
    public long RoutingId { get; set; }
    public int Level { get; set; }
}

/// <summary>One selected row of table 2 (NFA_FOR_APPROVAL).</summary>
public sealed class RestructureDocumentRef
{
    public long NfaId { get; set; }
    [Required] public string DocumentNo { get; set; } = string.Empty;
}

public sealed class RestructureApplyRequest : RestructureRequest
{
    [MaxLength(5000)] public List<RestructureRoutingRef> Routings { get; set; } = [];
    [MaxLength(5000)] public List<RestructureDocumentRef> Documents { get; set; } = [];
}
