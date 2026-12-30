using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>User Maintenance → Import from HR4U → "Download Search Results".</summary>
public sealed class Hr4uDownloadRequest
{
    [Required, MinLength(1), MaxLength(500)]
    public List<string> EmployeeCodes { get; set; } = [];
}

/// <summary>User Maintenance → Import from HR4U → row "Import".</summary>
public sealed class Hr4uImportRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string EmployeeCode { get; set; } = string.Empty;
}

/// <summary>Missing Data → Import selected.</summary>
public sealed class Hr4uImportListRequest
{
    [Required, MinLength(1), MaxLength(50, ErrorMessage = "At most 50 employees at a time.")]
    public List<string> EmployeeCodes { get; set; } = [];
}
