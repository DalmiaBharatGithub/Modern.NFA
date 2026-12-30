using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>NAFA – NFA chat assistant (live chat, search, counts, Excel export).</summary>
[Route("api/agent")]
public sealed class AgentController(INafaAgentService agent) : BaseApiController
{
    /// <summary>Financial years to choose from and what the user may do.</summary>
    [HttpGet("start")]
    [ProducesResponseType(typeof(ApiResponse<AgentStartDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Start(CancellationToken ct) => Envelope(await agent.StartAsync(CurrentUser, ct));

    /// <summary>Send one chat message. Pass the previous reply's <c>filter</c> as <c>context</c> to narrow results.</summary>
    [HttpPost("chat"), EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(ApiResponse<AgentReplyDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Chat([FromBody] AgentChatRequest request, CancellationToken ct) =>
        Envelope(await agent.ChatAsync(CurrentUser, request, ct), "NAFA replied.");

    /// <summary>Re-run a structured search (remove a filter chip, count, list or export the current result).</summary>
    [HttpPost("query"), EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(ApiResponse<AgentReplyDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Query([FromBody] AgentQueryRequest request, CancellationToken ct) =>
        Envelope(await agent.QueryAsync(CurrentUser, request, ct), "NAFA replied.");

    /// <summary>Download an Excel file created by NAFA (only by the same user, until it expires).</summary>
    [HttpGet("exports/{id}")]
    [Produces("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download([FromRoute] string id, CancellationToken ct)
    {
        var (content, name) = await agent.DownloadAsync(CurrentUser, id, ct);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }
}
