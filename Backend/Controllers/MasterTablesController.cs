using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;

namespace NFA.Api.Controllers;

/// <summary>Generic master-table maintenance (MDM): Add / Edit / Active / Inactive for the whitelisted reference tables.</summary>
[Route("api/admin/masters/tables")]
public sealed class MasterTablesController(IMasterTableService masters, IUserDirectory directory, UnitScope scope) : BaseApiController
{
    /// <summary>An MDM user of one unit (Rule 12) changes only the lines of this unit; the other tables apply to all units and can be read.</summary>
    private async Task EnsureUnitAsync(string key, long? id, Dictionary<string, System.Text.Json.JsonElement>? values, CancellationToken ct)
    {
        if (await scope.LimitAsync(ct) is null) return;
        if (!key.Equals("lines", StringComparison.OrdinalIgnoreCase))
            throw new ForbiddenException("This table applies to all operating units. With Rule 12 you can read it; Admin or Rule 13 is needed to change it.");
        if (id is { } line) await scope.EnsureLineAsync(line, ct);
        var ou = values?.FirstOrDefault(v => v.Key.Equals("NLM_OU", StringComparison.OrdinalIgnoreCase)).Value;
        if (id is null || ou is { ValueKind: not System.Text.Json.JsonValueKind.Undefined }) await scope.EnsureUnitAsync(int.TryParse(ou?.ToString(), out var unit) ? unit : 0, ct);
    }

    /// <summary>Every master table has its own permission. Reading is allowed with any of them, because the forms take their lists from other tables.</summary>
    private async Task RequireAsync(string? key, CancellationToken ct)
    {
        var allowed = await directory.AccessibleFormsAsync(CurrentUser.UserId, MasterTableDef.All.Keys.Select(Forms.MasterTable), ct);
        if (key is null ? allowed.Count == 0 : !allowed.Contains(Forms.MasterTable(key), StringComparer.OrdinalIgnoreCase))
            throw new ForbiddenException("Access Denied. You do not have authorisation, please contact the administrator and try again.");
    }

    /// <summary>All maintainable tables and their metadata (for building the menu / screens).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MasterTableMetaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Catalog(CancellationToken ct) { await RequireAsync(null, ct); return Envelope(masters.Catalog()); }

    /// <summary>Metadata (columns, PK, active flag) for one table.</summary>
    [HttpGet("{key}/meta")]
    [ProducesResponseType(typeof(ApiResponse<MasterTableMetaDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Meta(string key, CancellationToken ct) { await RequireAsync(null, ct); return Envelope(masters.Meta(key)); }

    /// <summary>All rows of one table.</summary>
    [HttpGet("{key}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Dictionary<string, object?>>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(string key, CancellationToken ct) { await RequireAsync(null, ct); return Envelope(await masters.ListAsync(key, ct)); }

    [HttpPost("{key}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(string key, [FromBody] MasterRowRequest request, CancellationToken ct)
    {
        await RequireAsync(key, ct);
        await EnsureUnitAsync(key, null, request.Values, ct);
        return Created(new { id = await masters.CreateAsync(CurrentUser, key, request.Values, ct) }, "Record saved.");
    }

    [HttpPut("{key}/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(string key, long id, [FromBody] MasterRowRequest request, CancellationToken ct)
    {
        await RequireAsync(key, ct);
        await EnsureUnitAsync(key, id, request.Values, ct);
        await masters.UpdateAsync(CurrentUser, key, id, request.Values, ct);
        return Envelope<object?>(null, "Record updated.");
    }

    [HttpPut("{key}/{id:long}/active")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(string key, long id, [FromBody] MasterActiveRequest request, CancellationToken ct)
    {
        await RequireAsync(key, ct);
        await EnsureUnitAsync(key, id, null, ct);
        await masters.SetActiveAsync(CurrentUser, key, id, request.Active, ct);
        return Envelope<object?>(null, request.Active == 1 ? "Record activated." : "Record deactivated.");
    }
}
