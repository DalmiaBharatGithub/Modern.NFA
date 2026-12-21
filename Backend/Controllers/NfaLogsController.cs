using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>NFA log search (logs.aspx).</summary>
[Route("api/nfa-logs")]
[FormPermission(Forms.Logs)]
public sealed class NfaLogsController(INfaLogService logs, ILookupService lookups) : BaseApiController
{
    [HttpGet("user-context")]
    [ProducesResponseType(typeof(ApiResponse<LogUserContextDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UserContext(CancellationToken ct) => Envelope(await logs.UserContextAsync(CurrentUser, ct));

    [HttpPost("search")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LogRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromBody] LogSearchRequest request, CancellationToken ct) => Envelope(await logs.SearchAsync(CurrentUser, request, ct));

    /// <summary>Per-stage approval timeline for the Status Summary detail export ("O-O-O-O" holding days).</summary>
    [HttpPost("stages")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReportStageDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Stages([FromBody] List<long> documentNos, CancellationToken ct) =>
        Envelope(await logs.StagesAsync(documentNos ?? new List<long>(), ct));

    /// <summary>Requirement 6 — Activity Log Report (filtered, chronological per document).</summary>
    [HttpPost("activity-log")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ActivityLogRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ActivityLog([FromBody] ActivityLogFilter filter, CancellationToken ct) =>
        Envelope(await logs.ActivityLogAsync(CurrentUser, filter ?? new ActivityLogFilter(null, null, null, null, null, null, null), ct));

    /// <summary>Filter lists (getFilterDDN): financial-years, nfa-types, plants, departments, document-types, months, statuses, creators, approvers, collaborators, reviewers.</summary>
    [HttpGet("filters/{key}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Filter([FromRoute] string key, [FromQuery] int? nfaType, CancellationToken ct)
    {
        IReadOnlyList<OptionDto> data = key.ToLowerInvariant() switch
        {
            "financial-years" => await lookups.FinancialYearsAsync(ct),
            "nfa-types" => await lookups.NfaTypesAsync(ct),
            "plants" => await lookups.OperatingUnitsAsync(null, ct),
            "departments" => await lookups.DepartmentsAsync(ct),
            "document-types" => await lookups.DocumentTypesAsync(null, null, nfaType, ct),
            "months" => System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).Select((m, i) => new OptionDto(i + 1, m)).ToList(),
            "statuses" => await lookups.StatusesAsync(ct),
            "creators" => await lookups.UsersAsync(null, "CRT", ct),
            "approvers" => await lookups.UsersAsync(null, "APV", ct),
            "collaborators" => await lookups.UsersAsync(null, "CBI", ct),
            "reviewers" => await lookups.UsersAsync(null, "CBR", ct),
            _ => throw new NotFoundException("Unknown filter."),
        };
        return Envelope(data);
    }
}
