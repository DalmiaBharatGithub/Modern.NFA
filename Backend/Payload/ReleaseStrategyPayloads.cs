using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>Edit the approval levels of an existing strategy (its combination does not change; use Copy for another combination).</summary>
public sealed class RoutingUpdateRequest
{
    [Required, MinLength(1, ErrorMessage = "Please add at least one approval level and try again.")]
    public List<RoutingLevelItem> Levels { get; set; } = [];
}

/// <summary>Copy Release Strategy: the source is read only; the target combination and the reviewed levels create a new strategy.</summary>
public sealed class RoutingCopyRequest : RoutingKey
{
    [Range(1, long.MaxValue, ErrorMessage = "Please select the release strategy to copy.")]
    public long SourceRoutingId { get; set; }

    [Required, MinLength(1, ErrorMessage = "Please add at least one approval level and try again.")]
    public List<RoutingLevelItem> Levels { get; set; } = [];
}

/// <summary>One Excel row as text (codes or "code - name"); RowNumber = Excel row number for the error report.</summary>
public sealed class RoutingUploadRow
{
    public int RowNumber { get; set; }
    /// <summary>Optional. Filled in the downloaded list: the levels of this saved strategy are replaced by the rows of the file.</summary>
    [StringLength(20)] public string? RoutingId { get; set; }
    [StringLength(200)] public string? Business { get; set; }
    [StringLength(200)] public string? OperatingUnit { get; set; }
    [StringLength(200)] public string? PrGroup { get; set; }
    [StringLength(200)] public string? DocumentType { get; set; }
    [StringLength(200)] public string? Line { get; set; }
    [StringLength(50)] public string? Budget { get; set; }
    [StringLength(20)] public string? Level { get; set; }
    [StringLength(200)] public string? Approver { get; set; }
    [StringLength(30)] public string? DoaLimit { get; set; }
}

public sealed class RoutingUploadRequest
{
    [Required, MinLength(1, ErrorMessage = "The file has no data rows.")]
    public List<RoutingUploadRow> Rows { get; set; } = [];
}

/// <summary>Release strategy list: Business and OU are mandatory; the other fields narrow the list when given.</summary>
public sealed class RoutingListQuery
{
    [Range(1, int.MaxValue, ErrorMessage = "Please select the business.")] public int BusinessId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Please select the operating unit.")] public int OuId { get; set; }
    public int? PrgId { get; set; }
    public int? DocType { get; set; }
    public int? Budget { get; set; }
    public int? LineId { get; set; }
}
