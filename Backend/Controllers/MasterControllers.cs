using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;

namespace NFA.Api.Controllers;

/// <summary>Master Maintenance (MDM only): designations (enable / disable) and lines per operating unit.</summary>
[Route("api/admin/masters")]
[FormPermission(Forms.Masters)]
public sealed class AdminMastersController(IMasterDataService masters, UnitScope scope) : BaseApiController
{
    [HttpGet("designations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DesignationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Designations(CancellationToken ct) => Envelope(await masters.DesignationsAsync(ct));

    [HttpPut("designations/{code:int}/active")]
    [AllUnitsOnly]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetDesignationActive([FromRoute] int code, [FromBody] SetActiveRequest request, CancellationToken ct)
    {
        await masters.SetDesignationActiveAsync(CurrentUser, code, request.Active, ct);
        return Envelope<object>(null, request.Active == 1 ? "Designation enabled." : "Designation disabled. Existing users keep it; it is no longer offered for new assignments.");
    }

    [HttpGet("lines")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LineDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Lines([FromQuery] int? ouId, CancellationToken ct) => Envelope(await masters.LinesAsync(ouId, ct));

    [HttpPost("lines")]
    [ProducesResponseType(typeof(ApiResponse<LineDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateLine([FromBody] LineRequest request, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(request.OuId, ct);
        return Created(await masters.CreateLineAsync(CurrentUser, request, ct), "Line saved.");
    }

    [HttpPut("lines/{code:int}")]
    [ProducesResponseType(typeof(ApiResponse<LineDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateLine([FromRoute] int code, [FromBody] LineRequest request, CancellationToken ct)
    {
        await scope.EnsureLineAsync(code, ct);
        await scope.EnsureUnitAsync(request.OuId, ct);
        return Envelope(await masters.UpdateLineAsync(CurrentUser, code, request, ct), "Line saved.");
    }
}

/// <summary>User groups – part of User Maintenance (MDM only).</summary>
[Route("api/admin/groups")]
[FormPermission(Forms.Users)]
[AllUnitsOnly]
public sealed class AdminGroupsController(IGroupAdminService groups) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<GroupDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await groups.ListAsync(ct));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<GroupDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] GroupRequest request, CancellationToken ct) =>
        Created(await groups.CreateAsync(CurrentUser, request, ct), "Group saved.");

    [HttpPut("{code:int}")]
    [ProducesResponseType(typeof(ApiResponse<GroupDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] int code, [FromBody] GroupRequest request, CancellationToken ct) =>
        Envelope(await groups.UpdateAsync(CurrentUser, code, request, ct), "Group saved.");

    [HttpGet("{code:int}/members")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<GroupMemberDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Members([FromRoute] int code, CancellationToken ct) => Envelope(await groups.MembersAsync(code, ct));

    [HttpPut("{code:int}/members")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetMembers([FromRoute] int code, [FromBody] GroupMembersRequest request, CancellationToken ct)
    {
        await groups.SetMembersAsync(CurrentUser, code, request.UserIds, ct);
        return Envelope<object>(null, "Members saved. They now inherit the group's forms.");
    }

    [HttpGet("{code:int}/forms")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<GroupFormDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GroupForms([FromRoute] int code, CancellationToken ct) => Envelope(await groups.FormsAsync(code, ct));

    [HttpPut("{code:int}/forms")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetForms([FromRoute] int code, [FromBody] GroupFormsRequest request, CancellationToken ct)
    {
        await groups.SetFormsAsync(CurrentUser, code, request.Forms, ct);
        return Envelope<object>(null, "Group forms saved.");
    }
}
