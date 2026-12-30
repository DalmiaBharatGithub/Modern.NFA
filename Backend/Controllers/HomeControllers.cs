using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>Menu (Site.Master Create_Main_Menu, Human Resource excluded).</summary>
[Route("api/menu")]
public sealed class MenuController(IMenuService menu) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MenuGroupDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) => Envelope(await menu.GetMenuAsync(CurrentUser, ct));
}

/// <summary>Landing dashboard.</summary>
[Route("api/dashboard")]
public sealed class DashboardController(IDashboardService dashboard) : BaseApiController
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ApiResponse<DashboardSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(CancellationToken ct) => Envelope(await dashboard.SummaryAsync(CurrentUser, ct));

    [HttpGet("summary/trend")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<TrendPointDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Trend(CancellationToken ct) => Envelope(await dashboard.TrendAsync(CurrentUser, ct));

    /// <summary>Pending approvals per NFA type (Site.Master getApprover_Pending – bell icon).</summary>
    [HttpGet("pending-by-type")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PendingByTypeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PendingByType(CancellationToken ct) => Envelope(await dashboard.PendingByTypeAsync(CurrentUser, ct));

    [HttpGet("recent-documents")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<NfaListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Recent(CancellationToken ct) => Envelope(await dashboard.RecentAsync(CurrentUser, ct));

    /// <summary>Requirement 3 — all pending actions (approval, return, peer review) for the signed-in user.</summary>
    [HttpGet("pending-tasks")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PendingTaskDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PendingTasks(CancellationToken ct) => Envelope(await dashboard.PendingTasksAsync(CurrentUser, ct));
}

/// <summary>Version and environment of the API for the top bar. Signed-in users only, so that nobody else learns the version.</summary>
[Route("api/version")]
public sealed class VersionController(IHostEnvironment env) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public IActionResult Get() => Envelope<object>(new { version = typeof(VersionController).Assembly.GetName().Version?.ToString(3) ?? string.Empty, environment = env.EnvironmentName });
}

/// <summary>Liveness / database readiness probe (anonymous; no details exposed).</summary>
[Route("api/health")]
public sealed class HealthController(IDbExecutor db) : BaseApiController
{
    [HttpGet, AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        await db.ExecuteScalarAsync("SELECT 1", ct: ct); // throws 503 envelope when the DB is unreachable
        return Envelope<object>(new { status = "Healthy" }, "Service is healthy.");
    }
}
