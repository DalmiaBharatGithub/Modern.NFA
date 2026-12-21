using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>User maintenance (mentuser.aspx).</summary>
[Route("api/admin/users")]
[FormPermission(Forms.Users)]
public sealed class AdminUsersController(IUserAdminService users, IEmployeeProvisioningService hr4u, IEmployeeSyncService hr4uSync) : BaseApiController
{
    /// <summary>Search HR4U (MySQL employee_master) by employee code, name or e-mail. Read-only – nothing is saved.</summary>
    [HttpGet("hr4u")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uEmployeeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchHr4u([FromQuery] string? search, CancellationToken ct)
    {
        var (items, fromLocal) = await hr4u.SearchAsync(search, ct);
        return Envelope(items, fromLocal ? "HR4U is not reachable right now – showing the last synchronised data." : "Request completed successfully.");
    }

    /// <summary>HR4U Excel export – all employees (every employee_master column). Duplicate employee codes are exported once.</summary>
    [HttpGet("hr4u/export")]
    [ProducesResponseType(typeof(ApiResponse<Hr4uExportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportHr4uAll(CancellationToken ct)
    {
        var r = await hr4u.ExportAsync(null, ct);
        return Envelope(r, ExportMessage(r));
    }

    /// <summary>HR4U Excel export – one or several employees (search results / a single row).</summary>
    [HttpPost("hr4u/export")]
    [ProducesResponseType(typeof(ApiResponse<Hr4uExportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportHr4u([FromBody] Hr4uExportRequest request, CancellationToken ct)
    {
        var r = await hr4u.ExportAsync(request.EmployeeCodes, ct);
        return Envelope(r, ExportMessage(r));
    }

    private static string ExportMessage(Hr4uExportDto r) =>
        $"{r.Rows.Count} employee(s) exported{(r.Skipped > 0 ? $", {r.Skipped} duplicate / incomplete row(s) left out" : "")}" +
        (r.FromLocalCopy ? " – HR4U is not reachable, data is from the last synchronised copy." : ".");

    /// <summary>"Download Search Results": copy the listed employees from HR4U into the MSSQL employee_master.</summary>
    [HttpPost("hr4u/download")]
    [ProducesResponseType(typeof(ApiResponse<EmployeeSyncResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadHr4u([FromBody] Hr4uDownloadRequest request, CancellationToken ct)
    {
        var r = await hr4u.DownloadAsync(request.EmployeeCodes, ct);
        return Envelope(r, $"{r.Pulled} employee(s) downloaded: {r.Inserted} new, {r.Updated} updated, {r.Pulled - r.Inserted - r.Updated} unchanged.");
    }

    /// <summary>Row "Import": copy the employee into the MSSQL employee_master and insert / update NFA_USER_MASTER.</summary>
    [HttpPost("hr4u/import")]
    [ProducesResponseType(typeof(ApiResponse<Hr4uImportResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ImportHr4u([FromBody] Hr4uImportRequest request, CancellationToken ct)
    {
        var r = await hr4u.ImportAsync(CurrentUser, request.EmployeeCode, ct);
        return Envelope(r, r.Action switch
        {
            "Created" => "User created in NFA from HR4U.",
            "Updated" => "User updated in NFA from HR4U.",
            _ => $"Please complete: {string.Join(", ", r.Missing)}."
        });
    }

    /// <summary>Run the HR4U → MSSQL employee_master sync now (updated_on &gt; today - 1, plus employees not yet copied).</summary>
    [HttpPost("hr4u/sync")]
    [ProducesResponseType(typeof(ApiResponse<EmployeeSyncResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SyncHr4u(CancellationToken ct)
    {
        var r = await hr4uSync.SyncAsync(ct);
        return Envelope(r, $"HR4U sync done: {r.Inserted} new, {r.Updated} updated.");
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserMasterDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await users.ListAsync(ct));

    [HttpGet("{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] long userId, CancellationToken ct) =>
        Envelope((await users.ListAsync(ct)).FirstOrDefault(u => u.UserId == userId) ?? throw new NotFoundException("User not found."));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] UserMasterRequest request, CancellationToken ct) =>
        Created(await users.CreateAsync(CurrentUser, request, ct), "Record successfully saved.");

    [HttpPut("{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] long userId, [FromBody] UserMasterRequest request, CancellationToken ct) =>
        Envelope(await users.UpdateAsync(CurrentUser, userId, request, ct), "Record successfully saved.");

    [HttpGet("{userId:long}/authorisations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserAuthorisationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Authorisations([FromRoute] long userId, CancellationToken ct) => Envelope(await users.AuthorisationsAsync(userId, ct));

    [HttpPut("{userId:long}/authorisations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserAuthorisationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveAuthorisations([FromRoute] long userId, [FromBody] List<UserAuthorisationItem> items, CancellationToken ct) =>
        Envelope(await users.SaveAuthorisationsAsync(CurrentUser, userId, items, ct), "Authorisations saved.");

    /// <summary>Approver flags (SME initiator / flag, unit & universal approver) managed from the Authorisations screen.</summary>
    [HttpGet("{userId:long}/approver-flags")]
    [ProducesResponseType(typeof(ApiResponse<ApproverFlagsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApproverFlags([FromRoute] long userId, CancellationToken ct) => Envelope(await users.GetApproverFlagsAsync(userId, ct));

    [HttpPut("{userId:long}/approver-flags")]
    [ProducesResponseType(typeof(ApiResponse<ApproverFlagsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveApproverFlags([FromRoute] long userId, [FromBody] ApproverFlagsDto flags, CancellationToken ct) =>
        Envelope(await users.SaveApproverFlagsAsync(CurrentUser, userId, flags, ct), "Approver flags saved.");

    /// <summary>Set / reset the saved credential. The password is encrypted inside SQL Server (never stored or logged in clear text).</summary>
    [HttpPut("{userId:long}/credential")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetCredential([FromRoute] long userId, [FromBody] SetCredentialRequest request, CancellationToken ct)
    {
        await users.SetCredentialAsync(CurrentUser, userId, request, ct);
        return Envelope<object>(null, "Credential saved.");
    }
}

/// <summary>Release strategy maintenance (routing.aspx).</summary>
[Route("api/admin/routings")]
[FormPermission(Forms.Routing)]
public sealed class AdminRoutingsController(IRoutingAdminService routing, IReleaseStrategyService strategies) : BaseApiController
{
    /// <summary>Saved release strategy for a combination; 404 when none exists.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<RoutingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Search([FromQuery] RoutingKey key, CancellationToken ct) =>
        Envelope(await routing.SearchAsync(key, ct) ?? throw new NotFoundException("Release strategy not found."));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<RoutingCreatedDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] RoutingCreateRequest request, CancellationToken ct) =>
        Created(await routing.CreateAsync(CurrentUser, request, ct), "Release strategy saved.");

    /// <summary>Edit the approval levels of an existing strategy (same routing ID; previous levels go to NFA_ROUTING_LOGS).</summary>
    [HttpPut("{routingId:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] long routingId, [FromBody] RoutingUpdateRequest request, CancellationToken ct) =>
        Envelope<object>(null, await strategies.UpdateAsync(CurrentUser, routingId, request.Levels, ct));

    /// <summary>Copy Release Strategy: creates a new strategy (new routing ID) for the target combination; the source is not changed.</summary>
    [HttpPost("copy")]
    [ProducesResponseType(typeof(ApiResponse<RoutingCreatedDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Copy([FromBody] RoutingCopyRequest request, CancellationToken ct)
    {
        var code = await strategies.CopyAsync(CurrentUser, request, ct);
        return Created(new RoutingCreatedDto(code), $"Release strategy copied. New Routing ID : {code}");
    }

    /// <summary>Routing Logs popup: Present (NFA_ROUTING) and Logs (NFA_ROUTING_LOGS). Read-only.</summary>
    [HttpGet("{routingId:long}/history")]
    [ProducesResponseType(typeof(ApiResponse<RoutingHistoryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromRoute] long routingId, CancellationToken ct) => Envelope(await strategies.HistoryAsync(routingId, ct));

    /// <summary>Release strategy list for a business + OU (PR group, document type, budget, line optional). One row per level; also used for the Excel download.</summary>
    [HttpGet("list")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoutingListRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] RoutingListQuery query, CancellationToken ct) => Envelope(await strategies.ListAsync(query, ct));

    /// <summary>Reference lists for the blank Excel template.</summary>
    [HttpGet("template-data")]
    [ProducesResponseType(typeof(ApiResponse<RoutingTemplateDataDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> TemplateData(CancellationToken ct) => Envelope(await strategies.TemplateDataAsync(ct));

    /// <summary>Excel upload step 1: validate every row (nothing is saved).</summary>
    [HttpPost("upload/validate")]
    [ProducesResponseType(typeof(ApiResponse<RoutingUploadResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ValidateUpload([FromBody] RoutingUploadRequest request, CancellationToken ct)
    {
        var r = await strategies.ValidateUploadAsync(request.Rows, ct);
        return Envelope(r, r.Errors.Count == 0 ? $"{r.ValidStrategies} release strateg(ies) ready to save." : $"{r.Errors.Count} error(s) found. Correct the file and upload it again.");
    }

    /// <summary>Excel upload step 2: save all strategies in one transaction (nothing is saved when any row has an error).</summary>
    [HttpPost("upload/commit")]
    [ProducesResponseType(typeof(ApiResponse<RoutingUploadResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CommitUpload([FromBody] RoutingUploadRequest request, CancellationToken ct)
    {
        var r = await strategies.CommitUploadAsync(CurrentUser, request.Rows, ct);
        var upd = r.UpdatedRoutingIds ?? [];
        var parts = new List<string>();
        if (r.CreatedRoutingIds.Count > 0) parts.Add($"{r.CreatedRoutingIds.Count} created ({string.Join(", ", r.CreatedRoutingIds)})");
        if (upd.Count > 0) parts.Add($"{upd.Count} updated ({string.Join(", ", upd)})");
        return Envelope(r, parts.Count > 0 ? $"Release strategies saved: {string.Join("; ", parts)}." : "No changes to save.");
    }

    [HttpDelete("{routingId:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] long routingId, CancellationToken ct)
    {
        await routing.DeleteAsync(CurrentUser, routingId, ct);
        return Envelope<object>(null, "Release strategy deleted.");
    }

    [HttpGet("approver-candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approvers([FromQuery] int businessId, [FromQuery] int ouId, [FromQuery] int prgId, [FromQuery] int docType, CancellationToken ct) =>
        Envelope(await routing.ApproverCandidatesAsync(businessId, ouId, prgId, docType, ct));

    /// <summary>Change-approver popup: validate an e-mail and return the eligible approver for the OU.</summary>
    [HttpGet("approver-by-email")]
    [ProducesResponseType(typeof(ApiResponse<RoutingApproverDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ApproverByEmail([FromQuery] int ouId, [FromQuery] string email, CancellationToken ct) =>
        Envelope(await strategies.ResolveApproverByEmailAsync(ouId, email, ct)
            ?? throw new NotFoundException("No active approver of this operating unit was found for that e-mail address."));

    /// <summary>Switch approver, step 1: the approver's routing levels and documents (two tables with row selection).</summary>
    [HttpPost("restructure/preview")]
    [ProducesResponseType(typeof(ApiResponse<RestructurePreviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RestructurePreview([FromBody] RestructureRequest request, CancellationToken ct) =>
        Envelope(await routing.PreviewRestructureAsync(request, ct));

    /// <summary>Switch approver, step 2: swap / add after / add before / remove for the selected routing levels and documents.</summary>
    [HttpPost("restructure/apply")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RestructureApply([FromBody] RestructureApplyRequest request, CancellationToken ct) =>
        Envelope<object>(null, await routing.ApplyRestructureAsync(CurrentUser, request, ct));
}

/// <summary>Approvers about to separate (last working day) with pending documents — menu/page + on-demand mail trigger.</summary>
[Route("api/admin/separation")]
[FormPermission(Forms.Separation)]
public sealed class SeparationController(ISeparationService separation) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SeparatingApproverDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await separation.ListAsync(ct));

    /// <summary>Queue the "SEPARATION OF APPROVER" mails now (approvers separating within the next 7 days).</summary>
    [HttpPost("notify")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Notify(CancellationToken ct) =>
        Envelope<object>(new { queued = await separation.NotifyAsync(ct) }, "Separation notices queued.");

    /// <summary>Scan for documents stuck on a de-activated approver and alert the plant + central MDM teams now.</summary>
    [HttpPost("mdm-scan")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MdmScan(CancellationToken ct) =>
        Envelope<object>(new { queued = await separation.NotifyStuckByInactiveApproverAsync(ct) }, "MDM alerts for stuck documents queued.");
}
