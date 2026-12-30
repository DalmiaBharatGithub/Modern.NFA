namespace NFA.Api.DTOs;

/// <summary>
/// Structured search understood from the chat. The client sends it back with the next message so the user can
/// narrow the previous result ("only approved", "in RGP plant"). Visibility rules are always applied on the server.
/// </summary>
public sealed class AgentFilterDto
{
    public List<long> DocNumbers { get; set; } = [];
    public List<int> FyStartYears { get; set; } = [];
    public List<int> PlantIds { get; set; } = [];
    public List<string> PlantNames { get; set; } = [];
    /// <summary>Created-date range, yyyy-MM-dd (inclusive).</summary>
    public string? FromDate { get; set; }
    public string? ToDate { get; set; }
    public string? CreatedBy { get; set; }
    public List<long> CreatedByIds { get; set; } = [];
    public string? ApprovedBy { get; set; }
    public List<long> ApprovedByIds { get; set; } = [];
    public string? PendingWith { get; set; }
    public List<long> PendingWithIds { get; set; } = [];
    /// <summary>0 draft, 1 under approval, 5 rejected, 7 returned, 9 approved.</summary>
    public List<int> Statuses { get; set; } = [];
    public string? Keyword { get; set; }

    // ---- the other columns of NFA_DOCUMENT_MASTER ----
    /// <summary>Full NFA number (NDM_DOCUMENT_NO).</summary>
    public string? DocumentNo { get; set; }
    /// <summary>NDM_PROPOSAL_COST in Lacs. With MinCostOver / MaxCostUnder the limit itself is not included ("above 50").</summary>
    public decimal? MinCost { get; set; }
    public decimal? MaxCost { get; set; }
    public bool MinCostOver { get; set; }
    public bool MaxCostUnder { get; set; }
    public List<AgentNameDto> Types { get; set; } = [];
    public List<AgentNameDto> DocTypes { get; set; } = [];
    public List<AgentNameDto> Departments { get; set; } = [];
    public List<AgentNameDto> Businesses { get; set; } = [];
    /// <summary>1 budgeted, 2 unbudgeted.</summary>
    public int? Budget { get; set; }
    /// <summary>Part of the linked proposal (NDM_REF_PRPOPOSAL).</summary>
    public string? Reference { get; set; }
    /// <summary>Release strategy of the document (NDM_RELSTR_ID).</summary>
    public long? Strategy { get; set; }
    /// <summary>The date range is the last change (NDM_CH_DATE), not the creation.</summary>
    public bool ByChangeDate { get; set; }
    /// <summary>cost_desc | cost_asc | oldest; empty = latest first.</summary>
    public string? SortBy { get; set; }
    /// <summary>Only the first rows of the sorted list ("top 5").</summary>
    public int? Top { get; set; }
    /// <summary>plant | department | type | doctype | business | creator | budget | month | status, for counts and costs.</summary>
    public string? GroupBy { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasDocument => DocNumbers.Count > 0 || !string.IsNullOrWhiteSpace(DocumentNo);

    public bool IsEmpty => DocumentNo is null && MinCost is null && MaxCost is null && Types.Count == 0 && DocTypes.Count == 0 && Departments.Count == 0
        && Businesses.Count == 0 && Budget is null && Reference is null && Strategy is null && SortBy is null && Top is null && DocNumbers.Count == 0 && FyStartYears.Count == 0 && PlantIds.Count == 0 && FromDate is null && ToDate is null
        && CreatedBy is null && ApprovedBy is null && PendingWith is null && Statuses.Count == 0 && string.IsNullOrWhiteSpace(Keyword);
}

public sealed record AgentNameDto(int Id, string Name);
public sealed record AgentChipDto(string Key, string Label);
/// <param name="Cost">Sum of the NFA cost in Lacs.</param>
public sealed record AgentBreakdownDto(string Label, int Count, decimal Cost = 0);
/// <summary>NFA cost in Lacs over all NFAs found.</summary>
public sealed record AgentCostDto(decimal Total, decimal Average, decimal Lowest, decimal Highest);
public sealed record AgentFieldDto(string Label, string Value);
/// <summary>Start of the chat window: the financial years to choose from.</summary>
public sealed record AgentStartDto(IReadOnlyList<AgentNameDto> Years, int CurrentYear, bool MaySearch, bool ReadOnly);

public sealed record AgentRowDto(
    string DocumentNo, long DocNumber, string Title, string FinancialYear, DateTime? CreatedOn, string CreatedBy,
    string Plant, string Department, string NfaType, string DocType, decimal Cost, int Status, string StatusText, string PendingWith,
    string Business = "", string Budget = "", long CreatedById = 0);

public sealed record AgentDocumentDto(
    AgentRowDto Summary, string Business, string Budget, DateTime? ApprovedOn, int Attachments, IReadOnlyList<ApprovalLevelDto> Levels)
{
    /// <summary>The other columns of NFA_DOCUMENT_MASTER that have a value.</summary>
    public IReadOnlyList<AgentFieldDto> Fields { get; init; } = [];
}

public sealed record AgentExportDto(string Id, string FileName, int Rows, DateTime ExpiresAt, string Url);

public sealed class AgentReplyDto
{
    public string Text { get; set; } = string.Empty;
    /// <summary>detail | count | list | export | help | reset | clarify</summary>
    public string Intent { get; set; } = "help";
    public string Engine { get; set; } = "built-in";
    public AgentFilterDto Filter { get; set; } = new();
    public List<AgentChipDto> Chips { get; set; } = [];
    public int? Total { get; set; }
    public List<AgentBreakdownDto> ByStatus { get; set; } = [];
    /// <summary>Counts and costs by plant, or by what was asked for ("cost by department").</summary>
    public List<AgentBreakdownDto> ByPlant { get; set; } = [];
    public string GroupTitle { get; set; } = string.Empty;
    public AgentCostDto? Cost { get; set; }
    public List<AgentRowDto> Rows { get; set; } = [];
    public List<AgentDocumentDto> Documents { get; set; } = [];
    public AgentExportDto? Export { get; set; }
    public List<string> Suggestions { get; set; } = [];
}
