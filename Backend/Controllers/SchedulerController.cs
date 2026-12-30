using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Controllers;

/// <summary>In-app Scheduler (Administration) — configure jobs that chain built-in tasks on a repeat interval.</summary>
[Route("api/admin/scheduler")]
[FormPermission(Forms.Scheduler)]
[AllUnitsOnly]
public sealed class SchedulerController(ISchedulerService scheduler, JobEndpoints endpoints, JobErrorFiles errorFiles) : BaseApiController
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

    /// <summary>PUT: PATCH is not allowed by the CORS policy and is often blocked by IIS.</summary>
    [HttpPut("jobs/{id:long}/active")]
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

    /// <summary>Starts a job now (ignores the schedule). It runs in the background; follow it with GET progress.</summary>
    [HttpPost("jobs/{id:long}/run")]
    [ProducesResponseType(typeof(ApiResponse<JobRunDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RunNow([FromRoute] long id, CancellationToken ct) => Envelope(await scheduler.RunNowAsync(CurrentUser, id, ct), "Job started.");

    /// <summary>Progress and steps of the running or last run.</summary>
    [HttpGet("jobs/{id:long}/progress")]
    [ProducesResponseType(typeof(ApiResponse<JobRunDto>), StatusCodes.Status200OK)]
    public IActionResult Progress([FromRoute] long id) => Envelope(scheduler.Progress(id));

    [HttpGet("jobs/{id:long}/logs")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ScheduledJobLogDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logs([FromRoute] long id, CancellationToken ct) => Envelope(await scheduler.LogsAsync(id, ct));

    /// <summary>Where the job reads and writes: SQL statements, API requests, mail server. No user name or password.</summary>
    [HttpGet("jobs/{id:long}/endpoints")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<JobEndpointDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Endpoints([FromRoute] long id, CancellationToken ct) => Envelope(await endpoints.ListAsync(await scheduler.StepsAsync(id, ct), ct));

    /// <summary>Sends one reading request of the job and returns request and response. The statement comes from the server, never from the browser. Employee data: needs User Maintenance too.</summary>
    [HttpPost("jobs/{id:long}/endpoints/{endpointId}/test")]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<JobEndpointTestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Test([FromRoute] long id, [FromRoute] string endpointId, CancellationToken ct) =>
        Envelope(await endpoints.TestAsync(CurrentUser, await scheduler.StepsAsync(id, ct), endpointId, ct));

    /// <summary>Error file (CSV) of a run. Names of employees: needs User Maintenance too.</summary>
    [HttpGet("error-files/{name}")]
    [FormPermission(Forms.Users)]
    public IActionResult ErrorFile([FromRoute] string name) => File(errorFiles.Read(name), "text/csv", name);
}
