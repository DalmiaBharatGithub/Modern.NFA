using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

public sealed class RuleItemRequest
{
    [Required, RegularExpression("^(MENU|SUBMENU|SME_BUTTON)$", ErrorMessage = "Unknown rule component.")] public string Component { get; set; } = string.Empty;
    [Required, StringLength(50)] public string Target { get; set; } = string.Empty;
}

public sealed class RuleRequest
{
    [Required(ErrorMessage = "Please enter the rule name."), StringLength(100)] public string Name { get; set; } = string.Empty;
    [StringLength(500)] public string? Description { get; set; }
    [Range(1, 2)] public int Active { get; set; } = 1;
    [MaxLength(200)] public List<RuleItemRequest> Items { get; set; } = [];
    /// <summary>User types the rule is given to; null = keep.</summary>
    [MaxLength(50)] public List<int>? UserTypes { get; set; }
}

public sealed class UserRuleRequest
{
    /// <summary>true = add the rule to the user, false = remove it from the user (also when it comes with the user type).</summary>
    public bool Applied { get; set; }
}

public sealed class RuleUsersRequest
{
    [Required, MaxLength(5000)] public List<long> UserIds { get; set; } = [];
}

/// <summary>ACCESS_MGMT_TABLE entry of one user and Operating Unit.</summary>
public sealed class AccessEntryItem
{
    [Range(1, int.MaxValue, ErrorMessage = "Please select the operating unit.")] public int OuId { get; set; }
    [Range(1, 2)] public int Scope { get; set; } = 1;
    [Range(1, 2)] public int Dashboard { get; set; } = 1;
    [Range(1, 2)] public int FindNfa { get; set; } = 1;
    [Range(1, 2)] public int Report { get; set; } = 1;
    [Range(1, 2)] public int ActivityLog { get; set; } = 1;
    [Range(1, 2)] public int AdminAccess { get; set; } = 2;
    [Range(1, 2)] public int Active { get; set; } = 1;
}

public sealed class TemplateRequest
{
    /// <summary>0 = new. An existing personal template with the same name is overwritten.</summary>
    public long Id { get; set; }
    [Required, RegularExpression("^[A-Z_]{3,30}$")] public string Screen { get; set; } = "FIND_NFA";
    [Required(ErrorMessage = "Please enter the template name."), StringLength(100)] public string Name { get; set; } = string.Empty;
    /// <summary>JSON written by the screen (filters and columns).</summary>
    [NFA.Api.Services.RawText, Required, StringLength(50000)] public string Content { get; set; } = string.Empty;
    /// <summary>Available to all users – ADMIN only.</summary>
    public bool Shared { get; set; }
}

/// <summary>Corrected master values; null = leave the field as it is.</summary>
public sealed class UserMasterCorrectionRequest
{
    public int? BusinessId { get; set; }
    public int? OuId { get; set; }
    /// <summary>Department code (NFA_FUNCTIONS.NF_GROUP = COMMON_FUNCTION_GROUP.CFG_CODE) – the value sign-in and release strategies use.</summary>
    public int? PrgId { get; set; }
    public int? Designation { get; set; }
    [MaxLength(200)] public List<int>? LineIds { get; set; }
}
