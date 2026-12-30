using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Administration → Rules: built-in rules 1-13 and custom rules (menus, submenus, buttons → user types and users).</summary>
[Route("api/admin/rules")]
[FormPermission(Forms.Rules)]
[AllUnitsOnly]
public sealed class RulesController(IRuleAdminService rules) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RuleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await rules.ListAsync(ct));

    /// <summary>Active users with their rules: by default (user type, role) or allocated by an administrator, with the options of each rule.</summary>
    [HttpGet("allocations")]
    [ProducesResponseType(typeof(ApiResponse<RuleAllocationsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Allocations(CancellationToken ct) => Envelope(await rules.AllocationsAsync(ct));

    /// <summary>Menus and submenus a rule may contain (Administration and Master Maintenance are excluded).</summary>
    [HttpGet("catalog")]
    [ProducesResponseType(typeof(ApiResponse<RuleCatalogDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Catalog(CancellationToken ct) => Envelope(await rules.CatalogAsync(ct));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<RuleDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] RuleRequest request, CancellationToken ct) => Created(await rules.CreateAsync(CurrentUser, request, ct), "Rule saved.");

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<RuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] RuleRequest request, CancellationToken ct) => Envelope(await rules.UpdateAsync(CurrentUser, id, request, ct), "Rule saved.");

    [HttpDelete("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] int id, CancellationToken ct)
    {
        await rules.DeleteAsync(CurrentUser, id, ct);
        return Envelope<object>(null, "Rule deleted.");
    }

    [HttpGet("{id:int}/users")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<GroupMemberDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Users([FromRoute] int id, CancellationToken ct) => Envelope(await rules.UsersAsync(id, ct));

    /// <summary>Replaces the assigned users. The data lists users whose individual "Deny" still overrides the rule.</summary>
    [HttpPut("{id:int}/users")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<string>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetUsers([FromRoute] int id, [FromBody] RuleUsersRequest request, CancellationToken ct) =>
        Envelope(await rules.SetUsersAsync(CurrentUser, id, request.UserIds, ct), "Users of the rule saved.");
}

/// <summary>Operating Unit access of a user (ACCESS_MGMT_TABLE), maintained on the Rules screen.</summary>
[Route("api/admin/access")]
[FormPermission(Forms.Rules)]
[AllUnitsOnly]
public sealed class AccessController(IAccessAdminService access) : BaseApiController
{
    [HttpGet("{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<UserAccessDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] long userId, CancellationToken ct) => Envelope(await access.GetAsync(userId, ct));

    [HttpPut("{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<UserAccessDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Save([FromRoute] long userId, [FromBody] List<AccessEntryItem> entries, CancellationToken ct) =>
        Envelope(await access.SaveAsync(CurrentUser, userId, entries, ct), "Operating Unit access saved.");
}

/// <summary>Saved Find NFA templates: personal, or published by an ADMIN for all users (read-only for them).</summary>
[Route("api/templates")]
[FormPermission(Forms.Logs)]
public sealed class TemplatesController(ITemplateService templates) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<TemplateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string screen = "FIND_NFA", CancellationToken ct = default) => Envelope(await templates.ListAsync(CurrentUser, screen, ct));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<TemplateDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Save([FromBody] TemplateRequest request, CancellationToken ct) => Envelope(await templates.SaveAsync(CurrentUser, request, ct), "Template saved.");

    [HttpDelete("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] long id, CancellationToken ct)
    {
        await templates.DeleteAsync(CurrentUser, id, ct);
        return Envelope<object>(null, "Template deleted.");
    }
}
