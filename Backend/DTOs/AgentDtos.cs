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

    public bool IsEmpty => DocNumbers.Count == 0 && FyStartYears.Count == 0 && PlantIds.Count == 0 && FromDate is null && ToDate is null
        && CreatedBy is null && ApprovedBy is null && PendingWith is null && Statuses.Count == 0 && string.IsNullOrWhiteSpace(Keyword);
}

public sealed record AgentChipDto(string Key, string Label);
public sealed record AgentBreakdownDto(string Label, int Count);

public sealed record AgentRowDto(
    string DocumentNo, long DocNumber, string Title, string FinancialYear, DateTime? CreatedOn, string CreatedBy,
    string Plant, string Department, string NfaType, string DocType, decimal Cost, int Status, string StatusText, string PendingWith);

public sealed record AgentDocumentDto(
    AgentRowDto Summary, string Business, string Budget, DateTime? ApprovedOn, int Attachments, IReadOnlyList<ApprovalLevelDto> Levels);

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
    public List<AgentBreakdownDto> ByPlant { get; set; } = [];
    public List<AgentRowDto> Rows { get; set; } = [];
    public List<AgentDocumentDto> Documents { get; set; } = [];
    public AgentExportDto? Export { get; set; }
    public List<string> Suggestions { get; set; } = [];
}
