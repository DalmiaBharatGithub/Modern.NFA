using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>In-app Scheduler (Administration) — configure jobs that chain built-in tasks on a repeat interval.</summary>
[Route("api/admin/scheduler")]
[FormPermission(Forms.Users)]
public sealed class SchedulerController(ISchedulerService scheduler) : BaseApiController
{
    /// <summary>The task catalogue a job can chain.</summary>
    [HttpGet("tasks")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ScheduledTaskDto>>), StatusCodes.Status200OK)]
    public IActionResult Tasks() => Envelope(scheduler.Tasks());

    [HttpGet("jobs")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ScheduledJobDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Jobs(CancellationToken ct) => Envelope(await scheduler.JobsAsync(ct));

    [HttpPost("jobs")]
    [ProducesResponseType(typeof(ApiResponse<ScheduledJobDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] ScheduledJobRequest request, CancellationToken ct) =>
        Envelope(await scheduler.SaveAsync(CurrentUser, null, request, ct), "Scheduled job created.");

    [HttpPut("jobs/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<ScheduledJobDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] long id, [FromBody] ScheduledJobRequest request, CancellationToken ct) =>
        Envelope(await scheduler.SaveAsync(CurrentUser, id, request, ct), "Scheduled job updated.");

    [HttpPatch("jobs/{id:long}/active")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive([FromRoute] long id, [FromQuery] bool active, CancellationToken ct)
    {
        await scheduler.SetActiveAsync(CurrentUser, id, active, ct);
        return Envelope(active ? "Job activated." : "Job deactivated.", active ? "Job activated." : "Job deactivated.");
    }

    [HttpDelete("jobs/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] long id, CancellationToken ct)
    {
        await scheduler.DeleteAsync(CurrentUser, id, ct);
        return Envelope("Job deleted.", "Job deleted.");
    }

    /// <summary>Run a job immediately (ignores the schedule).</summary>
    [HttpPost("jobs/{id:long}/run")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RunNow([FromRoute] long id, CancellationToken ct)
    {
        var detail = await scheduler.RunNowAsync(id, ct);
        return Envelope(detail, "Job executed.");
    }

    [HttpGet("jobs/{id:long}/logs")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ScheduledJobLogDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logs([FromRoute] long id, CancellationToken ct) => Envelope(await scheduler.LogsAsync(id, ct));
}
