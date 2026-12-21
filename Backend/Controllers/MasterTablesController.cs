using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Generic master-table maintenance (MDM): Add / Edit / Active / Inactive for the whitelisted reference tables.</summary>
[Route("api/admin/masters/tables")]
[FormPermission(Forms.Masters)]
public sealed class MasterTablesController(IMasterTableService masters) : BaseApiController
{
    /// <summary>All maintainable tables and their metadata (for building the menu / screens).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MasterTableMetaDto>>), StatusCodes.Status200OK)]
    public IActionResult Catalog() => Envelope(masters.Catalog());

    /// <summary>Metadata (columns, PK, active flag) for one table.</summary>
    [HttpGet("{key}/meta")]
    [ProducesResponseType(typeof(ApiResponse<MasterTableMetaDto>), StatusCodes.Status200OK)]
    public IActionResult Meta(string key) => Envelope(masters.Meta(key));

    /// <summary>All rows of one table.</summary>
    [HttpGet("{key}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Dictionary<string, object?>>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(string key, CancellationToken ct) => Envelope(await masters.ListAsync(key, ct));

    [HttpPost("{key}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(string key, [FromBody] MasterRowRequest request, CancellationToken ct) =>
        Created(new { id = await masters.CreateAsync(CurrentUser, key, request.Values, ct) }, "Record saved.");

    [HttpPut("{key}/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(string key, long id, [FromBody] MasterRowRequest request, CancellationToken ct)
    {
        await masters.UpdateAsync(CurrentUser, key, id, request.Values, ct);
        return Envelope<object?>(null, "Record updated.");
    }

    [HttpPut("{key}/{id:long}/active")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(string key, long id, [FromBody] MasterActiveRequest request, CancellationToken ct)
    {
        await masters.SetActiveAsync(CurrentUser, key, id, request.Active, ct);
        return Envelope<object?>(null, request.Active == 1 ? "Record activated." : "Record deactivated.");
    }
}
