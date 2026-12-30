using System.ComponentModel.DataAnnotations;
using NFA.Api.DTOs;

namespace NFA.Api.Payload;

/// <summary>One chat message to NAFA. Context = the filter of the previous answer (enables narrowing).</summary>
public sealed class AgentChatRequest
{
    [Required(ErrorMessage = "Please type a question."), StringLength(500, ErrorMessage = "Please keep the question under 500 characters.")]
    public string Message { get; set; } = string.Empty;
    public AgentFilterDto? Context { get; set; }
    /// <summary>Start of the selected financial year (2026 = 2026-27). Empty = the current one. NAFA never searches another year.</summary>
    [Range(1991, 2099, ErrorMessage = "Please select a financial year.")] public int? FinancialYear { get; set; }
}

/// <summary>Re-run a structured search (chip removed, "Download Excel" clicked) without free text.</summary>
public sealed class AgentQueryRequest
{
    [Required] public AgentFilterDto Filter { get; set; } = new();
    /// <summary>Start of the selected financial year; empty = the current one.</summary>
    [Range(1991, 2099, ErrorMessage = "Please select a financial year.")] public int? FinancialYear { get; set; }
    /// <summary>list | count | export</summary>
    [Required, RegularExpression("^(list|count|export)$", ErrorMessage = "Intent must be list, count or export.")]
    public string Intent { get; set; } = "list";
    /// <summary>Chip key to remove before running (e.g. "plant:12", "fy", "status:9").</summary>
    [StringLength(60)] public string? RemoveChip { get; set; }
}
