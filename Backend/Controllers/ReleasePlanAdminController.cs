using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;

namespace NFA.Api.Controllers;

/// <summary>
/// Release Strategy Allocation (Administration) — allocate a release strategy (NFA_ROUTING) to a user in
/// NFA_USER_RELEASE_PLANS. Part 1 of the mandatory release-strategy validation. Guarded by the Routing
/// (release-strategy maintenance) permission.
/// </summary>
[Route("api/admin/release-plans")]
[FormPermission(Forms.ReleaseAllocation)]
public sealed class ReleasePlanAdminController(IReleasePlanAdminService plans, UnitScope scope) : BaseApiController
{
    /// <summary>Release strategies (NFA_ROUTING) matching the filter, one row per strategy code.</summary>
    [HttpGet("strategies")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanStrategyRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Strategies([FromQuery] int businessId, [FromQuery] int ouId,
        [FromQuery] int? prgId, [FromQuery] int? docType, [FromQuery] int? budget, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(ouId, ct);
        return Envelope(await plans.SearchStrategiesAsync(new ReleasePlanStrategyQuery(businessId, ouId, prgId, docType, budget), ct));
    }

    /// <summary>Approver levels of one strategy — the "View Approvers" cross-check.</summary>
    [HttpGet("strategies/{code:long}/approvers")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanApproverRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approvers([FromRoute] long code, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(code, ct);
        return Envelope(await plans.StrategyApproversAsync(code, ct));
    }

    /// <summary>Users who have the strategy (tab Members).</summary>
    [HttpGet("strategies/{code:long}/members")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanMemberRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Members([FromRoute] long code, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(code, ct);
        return Envelope(await scope.OwnUsersAsync(await plans.MembersAsync(code, ct), x => x.UserId, ct));
    }

    /// <summary>Active users of the operating unit who do not have the strategy (tab Available Users).</summary>
    [HttpGet("strategies/{code:long}/candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanCandidateRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Candidates([FromRoute] long code, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(code, ct);
        return Envelope(await scope.OwnUsersAsync(await plans.CandidatesAsync(code, ct), x => x.UserId, ct));
    }

    /// <summary>Take the strategy away from one user.</summary>
    [HttpDelete("strategies/{code:long}/members/{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveMember([FromRoute] long code, [FromRoute] long userId, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(code, ct);
        await scope.EnsureUserAsync(userId, ct);
        var message = await plans.RemoveMemberAsync(CurrentUser, code, userId, ct);
        return Envelope(message, message);
    }

    /// <summary>Search active users by name / e-mail / code.</summary>
    [HttpGet("users")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanUserRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Users([FromQuery] string? search, CancellationToken ct) =>
        Envelope(await plans.SearchUsersAsync(search, ct, (await scope.LimitAsync(ct))?.OuId));

    /// <summary>Active allocations; pass userId to filter to one user.</summary>
    [HttpGet("allocations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReleasePlanAllocationRow>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Allocations([FromQuery] long userId, CancellationToken ct) =>
        Envelope(await scope.OwnUsersAsync(await plans.AllocationsAsync(userId, ct), x => x.UserId, ct));

    /// <summary>Allocate a strategy to a user (document type &amp; budget are taken from the strategy).</summary>
    [HttpPost("allocate")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Allocate([FromBody] ReleasePlanAllocateRequest request, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(request.Code, ct);
        await scope.EnsureUserAsync(request.UserId, ct);
        var message = await plans.AllocateAsync(CurrentUser, request.Code, request.UserId, ct);
        return Envelope(message, message);
    }

    /// <summary>Remove (deactivate) an allocation.</summary>
    [HttpDelete("allocations/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Deallocate([FromRoute] long id, CancellationToken ct)
    {
        await scope.EnsureAllocationAsync(id, ct);
        var message = await plans.DeallocateAsync(CurrentUser, id, ct);
        return Envelope(message, message);
    }
}
