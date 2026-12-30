using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>NFA log search (logs.aspx).</summary>
[Route("api/nfa-logs")]
public sealed class NfaLogsController(INfaLogService logs, ILookupService lookups, IUserDirectory directory) : BaseApiController
{
    /// <summary>Operating Units assigned to the user for a screen: area = FIND | REPORT | DASHBOARD | ACTIVITY.</summary>
    [HttpGet("my-units")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MyUnits([FromQuery] string? area, CancellationToken ct) =>
        Envelope(await logs.MyUnitsAsync(CurrentUser, NFA.Api.Services.OuAccess.Parse(area), ct));

    [HttpGet("user-context")]
    [ProducesResponseType(typeof(ApiResponse<LogUserContextDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UserContext(CancellationToken ct) => Envelope(await logs.UserContextAsync(CurrentUser, ct));

    [HttpPost("search")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LogRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromBody] LogSearchRequest request, CancellationToken ct)
    {
        // Find NFA and Reports are separate permissions; the dashboard is open to every signed-in user (its data is limited per OU).
        var form = NFA.Api.Services.OuAccess.Parse(request.Area) switch
        {
            NFA.Api.Services.AccessArea.Dashboard => null,
            NFA.Api.Services.AccessArea.Report => Forms.Reports,
            NFA.Api.Services.AccessArea.ActivityLog => Forms.ActivityLog,
            _ => Forms.Logs,
        };
        if (form is not null && !await directory.HasAccessAsync(CurrentUser, form, ct))
            throw new ForbiddenException("Access Denied. You do not have authorisation, please contact the administrator and try again.");
        return Envelope(await logs.SearchAsync(CurrentUser, request, ct));
    }

    /// <summary>Per-stage approval timeline for the Status Summary detail export ("O-O-O-O" holding days).</summary>
    [HttpPost("stages")]
    [FormPermission(Forms.Reports)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReportStageDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Stages([FromBody] List<long> documentNos, CancellationToken ct) =>
        Envelope(await logs.StagesAsync(CurrentUser, documentNos ?? new List<long>(), ct));

    /// <summary>Requirement 6 — Activity Log Report (filtered, chronological per document).</summary>
    [HttpPost("activity-log")]
    [FormPermission(Forms.ActivityLog)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ActivityLogRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ActivityLog([FromBody] ActivityLogFilter filter, CancellationToken ct) =>
        Envelope(await logs.ActivityLogAsync(CurrentUser, filter ?? new ActivityLogFilter(null, null, null, null, null, null, null), ct));

    /// <summary>Filter lists (getFilterDDN): financial-years, nfa-types, plants, departments, document-types, months, statuses, creators, approvers, collaborators, reviewers.</summary>
    [HttpGet("filters/{key}")]
    [FormPermission(Forms.Logs, Forms.Reports, Forms.ActivityLog)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Filter([FromRoute] string key, [FromQuery] int? nfaType, CancellationToken ct)
    {
        IReadOnlyList<OptionDto> data = key.ToLowerInvariant() switch
        {
            "financial-years" => await lookups.FinancialYearsAsync(ct),
            "nfa-types" => await lookups.NfaTypesAsync(ct),
            "plants" => await logs.MyUnitsAsync(CurrentUser, NFA.Api.Services.AccessArea.FindNfa, ct),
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
