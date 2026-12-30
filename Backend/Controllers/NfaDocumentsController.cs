using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Compose / commercial NFA documents. Document numbers are passed URL-encoded (e.g. NFA%2FCEM%2F2526%2F000011).</summary>
[Route("api/nfa")]
public sealed class NfaDocumentsController(INfaDocumentService documents, IUserDirectory directory, NFA.Api.Services.ScreenResolver screens, IClarificationValidationService clarificationValidator, INotificationService notifications) : BaseApiController
{
    /// <summary>Mail communication log (NFA_COMMUNICATION) for an NFA — the compose "Comm" tab.</summary>
    [HttpGet("documents/{documentNo}/communications")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MailCommunicationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Communications([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await notifications.CommunicationsAsync(no, ct));
    }

    /// <summary>My NFAs for a screen (docGrid). nfaType narrows the General NFA screen to CAPEX (1) or OPEX (2); custom = Custom NFA documents only.</summary>
    [HttpGet("documents/mine")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<NfaListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine([FromQuery] string screen, [FromQuery] int? nfaType, [FromQuery] bool custom, CancellationToken ct)
    {
        await EnsureScreenAsync(screen, ct, nfaType: nfaType, custom: custom);
        return Envelope(await documents.MyDocumentsAsync(CurrentUser, screen, nfaType, custom, ct));
    }

    [HttpGet("documents/{documentNo}")]
    [ProducesResponseType(typeof(ApiResponse<NfaDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Details([FromRoute] string documentNo, CancellationToken ct) =>
        Envelope(await documents.DetailsAsync(CurrentUser, DocumentNo(documentNo), ct));

    /// <summary>Create a draft (CREATE_NFA_MASTER, status 0).</summary>
    [HttpPost("documents")]
    [ProducesResponseType(typeof(ApiResponse<SaveResultDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] NfaSaveRequest request, CancellationToken ct)
    {
        await EnsureScreenAsync(request.Screen, ct, docType: request.DocType);
        request.DocumentNo = null;
        var result = await documents.SaveDraftAsync(CurrentUser, request, ct);
        return Created(result, result.Message);
    }

    /// <summary>Update a draft (UPDATE_NFA_MASTER, status 3).</summary>
    [HttpPut("documents/{documentNo}")]
    [ProducesResponseType(typeof(ApiResponse<SaveResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromRoute] string documentNo, [FromBody] NfaSaveRequest request, CancellationToken ct)
    {
        await EnsureScreenAsync(request.Screen, ct, docType: request.DocType, documentNo: DocumentNo(documentNo));
        request.DocumentNo = DocumentNo(documentNo);
        var result = await documents.SaveDraftAsync(CurrentUser, request, ct);
        return Envelope(result, result.Message);
    }

    /// <summary>Submit for approval (status 1 new / 4 existing) – creates the release strategy and queues the "NFA SUBMIT" mail. Use "new" when no draft exists.</summary>
    [HttpPost("documents/{documentNo}/submit")]
    [ProducesResponseType(typeof(ApiResponse<SaveResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Submit([FromRoute] string documentNo, [FromBody] NfaSaveRequest request, CancellationToken ct)
    {
        var no = documentNo.Equals("new", StringComparison.OrdinalIgnoreCase) ? "new" : DocumentNo(documentNo);
        await EnsureScreenAsync(request.Screen, ct, docType: request.DocType, documentNo: no == "new" ? null : no);
        var result = await documents.SubmitAsync(CurrentUser, no, request, ct);
        return Envelope(result, result.Message);
    }

    /// <summary>Re-submit a returned NFA with the reply text (rtnProcess_Approval).</summary>
    [HttpPost("documents/{documentNo}/resubmit")]
    [ProducesResponseType(typeof(ApiResponse<SaveResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Resubmit([FromRoute] string documentNo, [FromBody] NfaResubmitRequest request, CancellationToken ct)
    {
        await EnsureScreenAsync(request.Screen, ct, docType: request.DocType, documentNo: DocumentNo(documentNo));
        var result = await documents.ResubmitAsync(CurrentUser, DocumentNo(documentNo), request, ct);
        return Envelope(result, result.Message);
    }

    /// <summary>Delete a draft (REMOVE_NFA).</summary>
    [HttpDelete("documents/{documentNo}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Remove([FromRoute] string documentNo, CancellationToken ct) =>
        Envelope<object>(null, await documents.RemoveAsync(CurrentUser, DocumentNo(documentNo), ct));

    [HttpGet("documents/{documentNo}/approvals")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApprovalLevelDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approvals([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ApprovalsAsync(no, ct));
    }

    [HttpGet("documents/{documentNo}/clarifications")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ThreadDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Clarifications([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ClarificationsAsync(no, ct));
    }

    /// <summary>Return Log: every return, reply and resubmission of the document, oldest first (Clarification tab).</summary>
    [HttpGet("documents/{documentNo}/return-log")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ReturnLogDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReturnLog([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ReturnLogAsync(no, ct));
    }

    /// <summary>Open returns for the reply / re-approve window: question addressed to the user and the approvers it can be sent to.</summary>
    [HttpGet("documents/{documentNo}/return-chain")]
    [ProducesResponseType(typeof(ApiResponse<ReturnChainDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReturnChain([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ReturnChainAsync(CurrentUser, no, ct));
    }

    /// <summary>Requirement 4 — advisory AI/heuristic validation of a clarification response before submit.
    /// Advisory only: it never changes the response or the approval outcome.</summary>
    [HttpPost("documents/{documentNo}/validate-clarification")]
    [ProducesResponseType(typeof(ApiResponse<ClarificationValidationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ValidateClarification([FromRoute] string documentNo, [FromBody] ClarificationValidationRequest request, CancellationToken ct)
    {
        await ReadableAsync(documentNo, ct);
        return Envelope(await clarificationValidator.ValidateAsync(request, ct));
    }

    [HttpGet("documents/{documentNo}/collaborations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ThreadDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Collaborations([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.CollaborationsAsync(no, ct));
    }

    /// <summary>Workflow audit events + return-entry history (Activity Log / Workflow History tab).</summary>
    [HttpGet("documents/{documentNo}/activity")]
    [ProducesResponseType(typeof(ApiResponse<DocumentActivityDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Activity([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ActivityAsync(no, ct));
    }

    /// <summary>Send a reminder e-mail to the approver currently holding the document.</summary>
    [HttpPost("documents/{documentNo}/remind"), EnableRateLimiting("mail")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Remind([FromRoute] string documentNo, [FromBody] RemindRequest request, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        await documents.RemindAsync(CurrentUser, no, request.ApproverId, ct);
        return Envelope<object>(new { sent = true }, "Reminder e-mail has been sent to the approver.");
    }

    /// <summary>Printable report (genReport).</summary>
    [HttpGet("documents/{documentNo}/report")]
    [ProducesResponseType(typeof(ApiResponse<ReportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Report([FromRoute] string documentNo, CancellationToken ct)
    {
        var no = await ReadableAsync(documentNo, ct);
        return Envelope(await documents.ReportAsync(no, ct));
    }

    /// <summary>Release strategy preview for a new NFA (getRouting / gsrou). Empty list = release strategy not found.</summary>
    [HttpGet("routing/preview")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApprovalLevelDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RoutingPreview([FromQuery] RoutingPreviewQuery query, CancellationToken ct) =>
        Envelope(await documents.RoutingPreviewAsync(CurrentUser, query, ct));

    /// <summary>Release strategy ID (NFA_ROUTING.NR_CODE), its highest DoA amount (Lacs) and whether the type is DoA-governed (NDT_DOA_FLAG = 1) for the creator's business / OU / PRG with the chosen type and plan.</summary>
    [HttpGet("routing/info")]
    [ProducesResponseType(typeof(ApiResponse<RoutingInfoDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RoutingInfo([FromQuery] RoutingPreviewQuery query, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(query.DocumentNo)) await ReadableAsync(query.DocumentNo, ct);
        return Envelope(await documents.RoutingInfoAsync(CurrentUser, query, ct));
    }

    /// <summary>Envelope action: request allocation of a release strategy that is present but not allocated to the creator.</summary>
    [HttpPost("routing/request-allocation"), EnableRateLimiting("mail")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestAllocation([FromBody] RequestAllocationDto request, CancellationToken ct)
    {
        var message = await documents.RequestAllocationAsync(CurrentUser, request.StrategyId, request.DocType, request.Budget, ct);
        return Envelope(message, message);
    }

    /// <summary>Approver candidates for a custom NFA approval matrix.</summary>
    [HttpGet("custom-approvers")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CandidateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CustomApprovers(CancellationToken ct) => Envelope(await documents.CustomApproverCandidatesAsync(CurrentUser, ct));

    /// <summary>Save the custom approval matrix before submit (btnCreate_Custome_Apvr). documentNo may be "new".</summary>
    [HttpPost("documents/{documentNo}/custom-approvers")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveCustomApprovers([FromRoute] string documentNo, [FromBody] List<CustomApproverItem> approvers, CancellationToken ct)
    {
        var no = documentNo.Equals("new", StringComparison.OrdinalIgnoreCase) ? null : DocumentNo(documentNo);
        await documents.SaveCustomApproversAsync(CurrentUser, no, approvers, ct);
        return Envelope<object>(null, "Approval matrix saved.");
    }

    /// <summary>
    /// Screen permission. Commercial screens: their own form id (Packing Bag and Fuel &amp; Coal are independent).
    /// General NFA (compose): Manufacturing (Capex) for NFA type 1, Manufacturing (Opex) for type 2 – the type comes from the
    /// query, the document type or the saved document; when it cannot be determined, either form is enough.
    /// Custom NFA (Rule 8): a custom document type and the Custom NFA list need their own form.
    /// </summary>
    private async Task EnsureScreenAsync(string? screen, CancellationToken ct, int? nfaType = null, int docType = 0, string? documentNo = null, bool? custom = null)
    {
        if (string.IsNullOrWhiteSpace(screen) || !(screen == Forms.Compose || Forms.Commercial.Contains(screen)))
            throw new BadRequestException("Unknown NFA screen.");

        string[] forms = [screen];
        if (screen == Forms.Compose)
        {
            var type = nfaType
                ?? (docType > 0 ? await screens.NfaTypeOfDocTypeAsync(docType, ct) : null)
                ?? (!string.IsNullOrWhiteSpace(documentNo) ? await screens.NfaTypeOfDocumentAsync(documentNo, ct) : null);
            if (custom == true || (docType > 0 ? await screens.IsCustomDocTypeAsync(docType, ct) : !string.IsNullOrWhiteSpace(documentNo) && await screens.IsCustomDocumentAsync(documentNo, ct)))
                forms = [Forms.CustomDocument];
            else if (type is int t && Forms.ComposeFormFor(t) is { } f)
                forms = [f];
            else
                forms = docType <= 0 && string.IsNullOrWhiteSpace(documentNo) ? [Forms.MfgCapex, Forms.MfgOpex, Forms.CustomDocument] : [Forms.MfgCapex, Forms.MfgOpex];
        }
        foreach (var f in forms)
            if (await directory.HasAccessAsync(CurrentUser, f, ct)) return;
        throw new ForbiddenException("Access Denied. You do not have authorisation, please contact the administrator and try again.");
    }

    private async Task<string> ReadableAsync(string raw, CancellationToken ct)
    {
        var no = DocumentNo(raw);
        if (!await documents.CanReadAsync(CurrentUser, no, ct)) throw new ForbiddenException("You are not authorised to view this NFA.");
        return no;
    }
}
