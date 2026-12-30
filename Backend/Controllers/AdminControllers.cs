using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;

namespace NFA.Api.Controllers;

/// <summary>User maintenance (mentuser.aspx).</summary>
[Route("api/admin/users")]
[FormPermission(Forms.Users, Forms.Authorisation, Forms.SyncUser, Forms.MissingEmployees, Forms.DiscrepancyReport, Forms.SyncErrors)]
[OwnUnitUser]
public sealed class AdminUsersController(IUserAdminService users, IEmployeeProvisioningService hr4u, IEmployeeSyncService hr4uSync, IHr4uIssueLog hr4uIssues, UnitScope scope) : BaseApiController
{
    /// <summary>Operating unit limit of the signed-in user: an MDM user of one unit (Rule 12), otherwise all units.</summary>
    [HttpGet("scope")]
    [FormPermission(Forms.Users, Forms.SyncUser, Forms.MissingEmployees, Forms.DiscrepancyReport, Forms.SyncErrors, Forms.Masters, Forms.Routing, Forms.Separation)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Scope(CancellationToken ct)
    {
        var l = await scope.LimitAsync(ct);
        return Envelope<object>(new { allUnits = l is null, ouId = l?.OuId, ouName = l?.Name });
    }

    /// <summary>Search HR4U (MySQL employee_master) by employee code, name or e-mail. Read-only – nothing is saved.</summary>
    [HttpGet("hr4u")]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uEmployeeDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchHr4u([FromQuery] string? search, CancellationToken ct)
    {
        var (items, fromLocal) = await hr4u.SearchAsync(search, ct);
        if (await scope.LimitAsync(ct) is { } unit) items = items.Where(i => i.OuId == unit.OuId).ToList();
        return Envelope(items, fromLocal ? "HR4U is not reachable right now – showing the last synchronised data." : "Request completed successfully.");
    }

    /// <summary>HR4U Excel export – all active employees with a dalmiabharat / dalmiacement e-mail (every employee_master column). Duplicate employee codes are exported once.</summary>
    [HttpGet("hr4u/export")]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<Hr4uExportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportHr4uAll(CancellationToken ct)
    {
        var r = await hr4u.ExportAsync(null, ct, (await scope.LimitAsync(ct))?.OuId);
        return Envelope(r, ExportMessage(r));
    }

    /// <summary>HR4U Excel export – one or several employees (search results / a single row).</summary>
    [HttpPost("hr4u/export")]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<Hr4uExportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportHr4u([FromBody] Hr4uExportRequest request, CancellationToken ct)
    {
        var r = await hr4u.ExportAsync(request.EmployeeCodes, ct, (await scope.LimitAsync(ct))?.OuId);
        return Envelope(r, ExportMessage(r));
    }

    private static string ExportMessage(Hr4uExportDto r) =>
        $"{r.Rows.Count} employee(s) exported{(r.Skipped > 0 ? $", {r.Skipped} duplicate / incomplete row(s) left out" : "")}" +
        (r.Excluded > 0 ? $"; {r.Excluded} inactive employee(s) or other e-mail domain(s) excluded" : "") +
        (r.FromLocalCopy ? " – HR4U is not reachable, data is from the last synchronised copy." : ".");

    /// <summary>"Download Search Results": copy the listed employees from HR4U into the MSSQL employee_master.</summary>
    [HttpPost("hr4u/download")]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<EmployeeSyncResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadHr4u([FromBody] Hr4uDownloadRequest request, CancellationToken ct)
    {
        var r = await hr4u.DownloadAsync(request.EmployeeCodes, ct);
        return Envelope(r, $"{r.Pulled} employee(s) downloaded: {r.Inserted} new, {r.Updated} updated, {r.Pulled - r.Inserted - r.Updated} unchanged." +
            (r.Pulled < request.EmployeeCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count() ? " Inactive employees and other e-mail domains were left out." : ""));
    }

    /// <summary>Row "Import": copy the employee into the MSSQL employee_master and insert / update NFA_USER_MASTER.</summary>
    [HttpPost("hr4u/import")]
    [FormPermission(Forms.SyncUser, Forms.MissingEmployees)]
    [ProducesResponseType(typeof(ApiResponse<Hr4uImportResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ImportHr4u([FromBody] Hr4uImportRequest request, CancellationToken ct)
    {
        var r = await hr4u.ImportAsync(CurrentUser, request.EmployeeCode, ct, (await scope.LimitAsync(ct))?.OuId);
        return Envelope(r, r.Action switch
        {
            "Created" => "User created in NFA from HR4U." + EmployeeProvisioningService.NotUpdated(r.Employee),
            "Updated" => "User updated in NFA from HR4U." + EmployeeProvisioningService.NotUpdated(r.Employee),
            _ => $"Please complete: {string.Join(", ", r.Missing)}."
        });
    }

    /// <summary>Report "Missing employees": employees whose HR4U record was created or modified in a period, compared with NFA_USER_MASTER.</summary>
    /// <param name="basis">created, modified or both (default).</param>
    [HttpGet("hr4u/missing")]
    [FormPermission(Forms.MissingEmployees, Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<Hr4uPeriodReportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MissingEmployees([FromQuery] DateTime from, [FromQuery] DateTime to, [FromQuery] string? basis, CancellationToken ct) =>
        Envelope(await hr4u.PeriodReportAsync(from, to, basis, (await scope.LimitAsync(ct))?.OuId, ct));

    /// <summary>Imports the selected employees of the report. One result per employee; a problem with one does not stop the others.</summary>
    [HttpPost("hr4u/import-list")]
    [FormPermission(Forms.MissingEmployees, Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uListImportDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ImportList([FromBody] Hr4uImportListRequest request, CancellationToken ct)
    {
        var r = await hr4u.ImportListAsync(CurrentUser, request.EmployeeCodes, (await scope.LimitAsync(ct))?.OuId, ct);
        int N(string a) => r.Count(x => x.Result == a);
        return Envelope(r, $"{N("Created")} created, {N("Updated")} updated, {N("NeedsInput")} need more values, {N("Failed")} not saved.");
    }

    /// <summary>Run the HR4U sync now: employee_master (updated_on &gt; today - 1, plus employees not yet copied), then NFA_USER_MASTER.</summary>
    [HttpPost("hr4u/sync")]
    [AllUnitsOnly]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<EmployeeSyncResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SyncHr4u(CancellationToken ct)
    {
        var r = await hr4uSync.SyncAsync(ct);
        return Envelope(r, $"HR4U sync done: {r.Inserted} new, {r.Updated} updated" + (r.Excluded > 0 ? $", {r.Excluded} inactive / other e-mail domain left out." : ".") +
            (r.Users is { } u ? $" NFA users: {u.Created} added, {u.Updated} updated" + (u.Issues > 0 ? $"; {u.Issues} problem(s) are in the error file." : ".") : ""));
    }

    /// <summary>"Why is this employee missing?" – checks one e-mail address from HR4U to NFA_USER_MASTER.</summary>
    [HttpGet("hr4u/trace")]
    [AllUnitsOnly]
    [FormPermission(Forms.SyncUser)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uTraceStepDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> TraceHr4u([FromQuery] string? email, CancellationToken ct) => Envelope(await hr4u.TraceAsync(email, ct));

    /// <summary>Rows of the discrepancy report of the last HR4U synchronisation.</summary>
    /// <param name="notSaved">true = only employees that could not be saved (Sync Error).</param>
    [HttpGet("hr4u/discrepancies/rows")]
    [FormPermission(Forms.SyncUser, Forms.DiscrepancyReport, Forms.SyncErrors)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uDiscrepancyDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Hr4uDiscrepancyRows([FromServices] IHr4uDiscrepancyService report, [FromQuery] bool notSaved, CancellationToken ct) =>
        Envelope(await report.ListAsync((await scope.LimitAsync(ct))?.OuId, notSaved, ct));

    /// <summary>Discrepancy report of the last HR4U synchronisation as an Excel file.</summary>
    [HttpGet("hr4u/discrepancies")]
    [FormPermission(Forms.SyncUser, Forms.DiscrepancyReport)]
    public async Task<IActionResult> Hr4uDiscrepancies([FromServices] IHr4uDiscrepancyService report, CancellationToken ct)
    {
        var (content, name) = await report.WorkbookAsync(ct, (await scope.LimitAsync(ct))?.OuId);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    /// <summary>Error files of the HR4U synchronisation, newest first.</summary>
    [HttpGet("hr4u/sync-errors")]
    [FormPermission(Forms.SyncUser, Forms.SyncErrors)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<Hr4uIssueFileDto>>), StatusCodes.Status200OK)]
    // The files hold all units, so an MDM user of one unit gets none; the rows of the own unit are in discrepancies/rows.
    public async Task<IActionResult> Hr4uErrorFiles(CancellationToken ct) => Envelope(await scope.LimitAsync(ct) is null ? hr4uIssues.List() : []);

    [HttpGet("hr4u/sync-errors/{name}")]
    [AllUnitsOnly]
    [FormPermission(Forms.SyncUser, Forms.SyncErrors)]
    public IActionResult Hr4uErrorFile([FromRoute] string name) => File(hr4uIssues.Read(name), "text/csv", name);

    /// <summary>Users whose business, lines, operating unit, department or designation does not match the master tables.</summary>
    [HttpGet("master-review")]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<UserMasterReviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MasterReview([FromServices] IUserMasterReviewService review, CancellationToken ct) 
    {
        var r = await review.ReviewAsync(ct);
        return Envelope(await scope.LimitAsync(ct) is { } unit ? r with { Rows = r.Rows.Where(x => x.OuId == unit.OuId).ToList() } : r);
    }

    /// <summary>Saves the corrected values of one user (only the fields that are sent are changed).</summary>
    [HttpPut("{userId:long}/master-review")]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CorrectMaster([FromServices] IUserMasterReviewService review, [FromRoute] long userId, [FromBody] UserMasterCorrectionRequest request, CancellationToken ct)
    {
        if (request.OuId is > 0 and var unit) await scope.EnsureUnitAsync(unit, ct);
        await review.CorrectAsync(CurrentUser, userId, request, ct);
        return Envelope<object>(null, "User updated in NFA_USER_MASTER.");
    }

    [HttpGet]
    [FormPermission(Forms.Users, Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserMasterDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await scope.LimitAsync(ct) is { } unit ? (await users.ListAsync(ct)).Where(u => u.OuId == unit.OuId).ToList() : await users.ListAsync(ct));

    [HttpGet("{userId:long}")]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] long userId, CancellationToken ct) =>
        Envelope((await users.ListAsync(ct)).FirstOrDefault(u => u.UserId == userId) ?? throw new NotFoundException("User not found."));

    [HttpPost]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] UserMasterRequest request, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(request.OuId, ct);
        await EnsureUnitRightsAsync(null, request.GroupIds, request.UniversalApprover, ct);
        return Created(await users.CreateAsync(CurrentUser, request, ct), "Record successfully saved.");
    }

    [HttpPut("{userId:long}")]
    [FormPermission(Forms.Users)]
    [ProducesResponseType(typeof(ApiResponse<UserMasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] long userId, [FromBody] UserMasterRequest request, CancellationToken ct)
    {
        await EnsureUnitRightsAsync(userId, request.GroupIds, request.UniversalApprover, ct);
        return Envelope(await users.UpdateAsync(CurrentUser, userId, request, ct), "Record successfully saved.");
    }

    /// <summary>Groups (MDM) and Universal Approver open data of other units, so an MDM user of one unit cannot give or remove them.</summary>
    private async Task EnsureUnitRightsAsync(long? userId, IReadOnlyCollection<int>? groups, int universal, CancellationToken ct)
    {
        if (await scope.LimitAsync(ct) is null) return;
        var now = userId is { } id ? (await users.ListAsync(ct)).FirstOrDefault(u => u.UserId == id) : null;
        if (groups is not null && !groups.ToHashSet().SetEquals(now?.GroupIds ?? []) || (universal == PermissionRules.Yes) != (now?.UniversalApprover == PermissionRules.Yes))
            throw new ForbiddenException("Groups and Universal Approver apply to all operating units. Admin or Rule 13 is needed to change them.");
    }

    [HttpGet("{userId:long}/authorisations")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserAuthorisationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Authorisations([FromRoute] long userId, CancellationToken ct) => Envelope(await users.AuthorisationsAsync(userId, ct));

    [HttpPut("{userId:long}/authorisations")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserAuthorisationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveAuthorisations([FromRoute] long userId, [FromBody] List<UserAuthorisationItem> items, CancellationToken ct) =>
        Envelope(await users.SaveAuthorisationsAsync(CurrentUser, userId, items, ct), "Authorisations saved.");

    /// <summary>Approver flags (SME initiator / flag, unit & universal approver) managed from the Authorisations screen.</summary>
    [HttpGet("{userId:long}/approver-flags")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<ApproverFlagsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApproverFlags([FromRoute] long userId, CancellationToken ct) => Envelope(await users.GetApproverFlagsAsync(userId, ct));

    [HttpPut("{userId:long}/approver-flags")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<ApproverFlagsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveApproverFlags([FromRoute] long userId, [FromBody] ApproverFlagsDto flags, CancellationToken ct)
    {
        await EnsureUnitRightsAsync(userId, null, flags.UniversalApprover, ct);
        return Envelope(await users.SaveApproverFlagsAsync(CurrentUser, userId, flags, ct), "Approver flags saved.");
    }

    /// <summary>Rules of the user with their origin: user type, this user, release strategy, flag.</summary>
    [HttpGet("{userId:long}/rules")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserRuleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Rules([FromServices] IRuleAdminService rules, [FromRoute] long userId, CancellationToken ct) => Envelope(await rules.UserRulesAsync(userId, ct));

    [HttpPut("{userId:long}/rules/{ruleId:int}")]
    [FormPermission(Forms.Authorisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UserRuleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetRule([FromServices] IRuleAdminService rules, [FromRoute] long userId, [FromRoute] int ruleId, [FromBody] UserRuleRequest request, CancellationToken ct) =>
        Envelope(await rules.SetUserRuleAsync(CurrentUser, userId, ruleId, request.Applied, ct), request.Applied ? "Rule added." : "Rule removed.");

    /// <summary>Set / reset the saved credential. The password is encrypted inside SQL Server (never stored or logged in clear text).</summary>
    [HttpPut("{userId:long}/credential")]
    [FormPermission(Forms.Users)]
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
public sealed class AdminRoutingsController(IRoutingAdminService routing, IReleaseStrategyService strategies, UnitScope scope) : BaseApiController
{
    /// <summary>Rows of an Excel file: the unit is written as code, name or "code - name".</summary>
    private async Task EnsureRowsAsync(IEnumerable<RoutingUploadRow> rows, CancellationToken ct)
    {
        if (await scope.LimitAsync(ct) is not { } unit) return;
        foreach (var r in rows)
        {
            var text = (r.OperatingUnit ?? string.Empty).Trim();
            var code = text.Split(' ', '-')[0];
            if (!(text.Equals(unit.Name, StringComparison.OrdinalIgnoreCase) || code == unit.OuId.ToString()))
                throw new ForbiddenException($"Row {r.RowNumber}: the operating unit '{text}' is not yours. You maintain only {unit.Name} (Rule 12).");
            if (long.TryParse(r.RoutingId?.Trim(), out var id) && id > 0) await scope.EnsureRoutingAsync(id, ct);
        }
    }

    /// <summary>Saved release strategy for a combination; 404 when none exists.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<RoutingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Search([FromQuery] RoutingKey key, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(key.OuId, ct);
        return Envelope(await routing.SearchAsync(key, ct) ?? throw new NotFoundException("Release strategy not found."));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<RoutingCreatedDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] RoutingCreateRequest request, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(request.OuId, ct);
        return Created(await routing.CreateAsync(CurrentUser, request, ct), "Release strategy saved.");
    }

    /// <summary>Edit the approval levels of an existing strategy (same routing ID; previous levels go to NFA_ROUTING_LOGS).</summary>
    [HttpPut("{routingId:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] long routingId, [FromBody] RoutingUpdateRequest request, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(routingId, ct);
        return Envelope<object>(null, await strategies.UpdateAsync(CurrentUser, routingId, request.Levels, await scope.IsAdministratorAsync(ct), ct));
    }

    /// <summary>Copy Release Strategy: creates a new strategy (new routing ID) for the target combination; the source is not changed.</summary>
    [HttpPost("copy")]
    [ProducesResponseType(typeof(ApiResponse<RoutingCreatedDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Copy([FromBody] RoutingCopyRequest request, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(request.OuId, ct);
        await scope.EnsureRoutingAsync(request.SourceRoutingId, ct);
        var code = await strategies.CopyAsync(CurrentUser, request, ct);
        return Created(new RoutingCreatedDto(code), $"Release strategy copied. New Routing ID : {code}");
    }

    /// <summary>Routing Logs popup: Present (NFA_ROUTING) and Logs (NFA_ROUTING_LOGS). Read-only.</summary>
    [HttpGet("{routingId:long}/history")]
    [ProducesResponseType(typeof(ApiResponse<RoutingHistoryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromRoute] long routingId, CancellationToken ct)
    {
        await scope.EnsureRoutingAsync(routingId, ct);
        return Envelope(await strategies.HistoryAsync(routingId, ct));
    }

    /// <summary>Switch approver in one NFA: its approver levels, and which of them can be changed (pending or not reached).</summary>
    [HttpGet("nfa-approvers")]
    [ProducesResponseType(typeof(ApiResponse<NfaApproversDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> NfaApprovers([FromQuery] string documentNo, CancellationToken ct)
    {
        await scope.EnsureDocumentAsync(DocumentNo(documentNo), ct);
        var r = await routing.NfaApproversAsync(DocumentNo(documentNo), ct);
        if (!await scope.IsAdministratorAsync(ct))
            r = r with { Message = r.Message.Length > 0 ? r.Message : "View only: the approvers of a created NFA are changed by an administrator.", Rows = r.Rows.Select(x => x with { CanChange = false }).ToList() };
        return Envelope(r);
    }

    [HttpPut("nfa-approvers")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SwitchNfaApprover([FromBody] NfaApproverSwitchRequest request, CancellationToken ct)
    {
        request.DocumentNo = DocumentNo(request.DocumentNo);
        await scope.EnsureAdministratorAsync(ct);
        await scope.EnsureDocumentAsync(request.DocumentNo, ct);
        return Envelope<object>(null, await routing.SwitchNfaApproverAsync(CurrentUser, request, ct));
    }

    /// <summary>Release strategy list for one Routing ID, or for a business + OU (department, document type, budget, line optional). One row per level; also used for the Excel download.</summary>
    [HttpGet("list")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoutingListRowDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] RoutingListQuery query, CancellationToken ct)
    {
        if (query.RoutingId is > 0) await scope.EnsureRoutingAsync(query.RoutingId.Value, ct);
        else await scope.EnsureUnitAsync(query.OuId, ct);
        return Envelope(await strategies.ListAsync(query, ct));
    }

    /// <summary>Reference lists for the blank Excel template.</summary>
    [HttpGet("template-data")]
    [ProducesResponseType(typeof(ApiResponse<RoutingTemplateDataDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> TemplateData(CancellationToken ct) => Envelope(await strategies.TemplateDataAsync(ct));

    /// <summary>Excel upload step 1: validate every row (nothing is saved).</summary>
    [HttpPost("upload/validate")]
    [ProducesResponseType(typeof(ApiResponse<RoutingUploadResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ValidateUpload([FromBody] RoutingUploadRequest request, CancellationToken ct)
    {
        await EnsureRowsAsync(request.Rows, ct);
        var r = await strategies.ValidateUploadAsync(request.Rows, ct);
        return Envelope(r, r.Errors.Count == 0 ? $"{r.ValidStrategies} release strateg(ies) ready to save." : $"{r.Errors.Count} error(s) found. Correct the file and upload it again.");
    }

    /// <summary>Excel upload step 2: save all strategies in one transaction (nothing is saved when any row has an error).</summary>
    [HttpPost("upload/commit")]
    [ProducesResponseType(typeof(ApiResponse<RoutingUploadResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CommitUpload([FromBody] RoutingUploadRequest request, CancellationToken ct)
    {
        await EnsureRowsAsync(request.Rows, ct);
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
        await scope.EnsureRoutingAsync(routingId, ct);
        await routing.DeleteAsync(CurrentUser, routingId, ct);
        return Envelope<object>(null, "Release strategy deleted.");
    }

    [HttpGet("approver-candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoutingApproverDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approvers([FromQuery] int ouId, CancellationToken ct)
    {
        await scope.EnsureUnitAsync(ouId, ct);
        return Envelope(await strategies.ApproversAsync(ouId, ct));
    }

    /// <summary>Filters of Switch Approver (units of the user), document types with DoA, and whether the user is an administrator.</summary>
    [HttpGet("restructure/options")]
    [ProducesResponseType(typeof(ApiResponse<SwitchOptionsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RestructureOptions(CancellationToken ct) =>
        Envelope(await routing.SwitchOptionsAsync(await scope.IsAdministratorAsync(ct), await scope.UnitsAsync(ct), ct));

    /// <summary>Change-approver popup: validate an e-mail and return the eligible approver for the OU.</summary>
    [HttpGet("approver-by-email")]
    [ProducesResponseType(typeof(ApiResponse<RoutingApproverDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ApproverByEmail([FromQuery] int ouId, [FromQuery] string email, CancellationToken ct) =>
        Envelope(await strategies.ResolveApproverByEmailAsync(ouId, email, ct)
            ?? throw new NotFoundException("No active approver of this operating unit was found for that e-mail address."));

    /// <summary>People for the list boxes of Switch Approver (units of the user).</summary>
    [HttpGet("restructure/approvers")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SwitchApproverDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RestructureApprovers(CancellationToken ct) => Envelope(await routing.SwitchApproversAsync(await scope.UnitsAsync(ct), ct));

    /// <summary>Switch approver, step 1: the approver's routing levels and documents (two tables with row selection).</summary>
    [HttpPost("restructure/preview")]
    [ProducesResponseType(typeof(ApiResponse<RestructurePreviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RestructurePreview([FromBody] RestructureRequest request, CancellationToken ct)
    {
        var r = await routing.PreviewRestructureAsync(request, ct);
        if (await scope.UnitsAsync(ct) is { } units) r = r with { Routings = r.Routings.Where(x => units.Contains(x.OuId)).ToList(), Documents = r.Documents.Where(x => units.Contains(x.OuId)).ToList() };
        return Envelope(r);
    }

    /// <summary>Switch approver, step 2: swap / add after / add before / remove for the selected routing levels and documents.</summary>
    [HttpPost("restructure/apply")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RestructureApply([FromBody] RestructureApplyRequest request, CancellationToken ct)
    {
        if (request.Documents.Count > 0) await scope.EnsureAdministratorAsync(ct);
        await scope.EnsureRoutingsInUnitsAsync(request.Routings.Select(x => x.RoutingId), ct);
        return Envelope<object>(null, await routing.ApplyRestructureAsync(CurrentUser, request, ct));
    }
}

/// <summary>Approvers about to separate (last working day) with pending documents — menu/page + on-demand mail trigger.</summary>
[Route("api/admin/separation")]
[FormPermission(Forms.Separation)]
public sealed class SeparationController(ISeparationService separation, UnitScope scope) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SeparatingApproverDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Envelope(await scope.OwnUsersAsync(await separation.ListAsync(ct), x => x.UserId, ct));

    /// <summary>Queue the "SEPARATION OF APPROVER" mails now (approvers separating within the next 7 days).</summary>
    [HttpPost("notify")]
    [AllUnitsOnly]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Notify(CancellationToken ct) =>
        Envelope<object>(new { queued = await separation.NotifyAsync(ct) }, "Separation notices queued.");

    /// <summary>Scan for documents stuck on a de-activated approver and alert the plant + central MDM teams now.</summary>
    [HttpPost("mdm-scan")]
    [AllUnitsOnly]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MdmScan(CancellationToken ct) =>
        Envelope<object>(new { queued = await separation.NotifyStuckByInactiveApproverAsync(ct) }, "MDM alerts for stuck documents queued.");
}
