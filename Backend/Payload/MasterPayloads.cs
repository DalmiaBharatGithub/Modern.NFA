using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>1 = Active / Yes, 2 = Inactive / No.</summary>
public sealed class SetActiveRequest
{
    [Range(1, 2, ErrorMessage = "Active must be 1 (Active) or 2 (Inactive).")]
    public int Active { get; set; }
}

public sealed class LineRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Please select the operating unit.")]
    public int OuId { get; set; }
    [Required(ErrorMessage = "Please enter the line name."), StringLength(150)]
    public string Description { get; set; } = string.Empty;
    [Range(1, 2)] public int Active { get; set; } = 1;
}

public sealed class GroupRequest
{
    [Required(ErrorMessage = "Please enter the group name."), StringLength(100)]
    public string Name { get; set; } = string.Empty;
    [StringLength(250)] public string? Description { get; set; }
    [Range(1, 2)] public int Active { get; set; } = 1;
}

public sealed class GroupMembersRequest
{
    [Required, MaxLength(5000)] public List<long> UserIds { get; set; } = [];
}

public sealed class GroupFormsRequest
{
    [Required, MaxLength(500)] public List<string> Forms { get; set; } = [];
}

/// <summary>Individual setting of one form for one user: 0 = inherit from groups (row removed), 1 = grant, 2 = deny.</summary>
public sealed class UserAuthorisationItem
{
    [Required] public string Form { get; set; } = string.Empty;
    [Range(0, 2)] public int Setting { get; set; }
}

/// <summary>HR4U Excel export of selected employees (one or several).</summary>
public sealed class Hr4uExportRequest
{
    [Required, MinLength(1), MaxLength(5000)] public List<string> EmployeeCodes { get; set; } = [];
}
