using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Approval inbox and actions (nfaApproval.aspx).</summary>
[Route("api/approvals")]
[FormPermission(Forms.Approval)]
public sealed class ApprovalsController(IApprovalService approvals) : BaseApiController
{
    /// <summary>bucket = PENDING | APPROVED | REJECTED | SEARCH, plus optional filters.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApprovalItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] ApprovalSearchQuery query, CancellationToken ct) =>
        Envelope(await approvals.SearchAsync(CurrentUser, query, ct));

    /// <summary>Buttons of the NFA Approval cards that the user may use (Rules and Authorisation screens).</summary>
    [HttpGet("buttons")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<string>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Buttons([FromServices] IUserDirectory directory, CancellationToken ct) =>
        Envelope(await directory.AccessibleFormsAsync(CurrentUser.UserId, ApprovalButtons.All.Select(b => b.Form), ct));

    [HttpGet("{nfaId:long}/return-users")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReturnUsers([FromRoute] long nfaId, CancellationToken ct) => Envelope(await approvals.ReturnUsersAsync(CurrentUser, nfaId, ct));

    [HttpPost("{nfaId:long}/approve")]
    [FormPermission(ApprovalButtons.Approve)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ApproveAsync(CurrentUser, nfaId, Normalise(request), ct));

    /// <summary>Answer a return and approve again: reply text, optional changes to the NFA and the receiver in the return chain.</summary>
    [HttpPost("{nfaId:long}/re-approve")]
    [FormPermission(ApprovalButtons.ReApprove)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReApprove([FromRoute] long nfaId, [FromBody] ReApproveRequest request, CancellationToken ct)
    {
        request.DocumentNo = DocumentNo(request.DocumentNo ?? string.Empty);
        return Envelope<object>(null, await approvals.ReApproveAsync(CurrentUser, nfaId, request, ct));
    }

    [HttpPost("{nfaId:long}/return")]
    [FormPermission(ApprovalButtons.Return)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Return([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ReturnAsync(CurrentUser, nfaId, Normalise(request), ct));

    [HttpPost("{nfaId:long}/reject")]
    [FormPermission(ApprovalButtons.Reject)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.RejectAsync(CurrentUser, nfaId, Normalise(request), ct));

    [HttpGet("forward-candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CandidateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForwardCandidates([FromQuery] string? documentNo, CancellationToken ct) =>
        Envelope(await approvals.ForwardCandidatesAsync(CurrentUser, string.IsNullOrWhiteSpace(documentNo) ? null : DocumentNo(documentNo), ct));

    /// <summary>Add additional approvers (AddAdditional_Approver).</summary>
    [HttpPost("{nfaId:long}/forward")]
    [FormPermission(ApprovalButtons.Forward)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Forward([FromRoute] long nfaId, [FromBody] ForwardRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ForwardAsync(CurrentUser, nfaId, request, ct));

    [HttpGet("tsm/{documentNo}/vendor-address")]
    [ProducesResponseType(typeof(ApiResponse<VendorAddressDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> VendorAddress([FromRoute] string documentNo, [FromServices] INfaDocumentService documents, CancellationToken ct)
    {
        var no = DocumentNo(documentNo);
        if (!await documents.CanReadAsync(CurrentUser, no, ct)) throw new ForbiddenException("You are not authorised to view this NFA.");
        return Envelope(await approvals.GetVendorAddressAsync(no, ct));
    }

    [HttpPut("tsm/{documentNo}/vendor-address")]
    [FormPermission(ApprovalButtons.Tsm)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateVendorAddress([FromRoute] string documentNo, [FromBody] VendorAddressPayload payload, CancellationToken ct) =>
        Envelope<object>(null, await approvals.UpdateVendorAddressAsync(CurrentUser, DocumentNo(documentNo), payload, ct));

    private static ApprovalActionRequest Normalise(ApprovalActionRequest r)
    {
        r.DocumentNo = DocumentNo(r.DocumentNo);
        return r;
    }
}

/// <summary>Collaboration / SME consultation (generatePeer_Click).</summary>
[Route("api/collaborations")]
[FormPermission(Forms.Approval)]
public sealed class CollaborationsController(IApprovalService approvals) : BaseApiController
{
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] CollaborationRequest request, CancellationToken ct)
    {
        request.DocumentNo = DocumentNo(request.DocumentNo);
        return Envelope<object>(null, await approvals.CollaborateAsync(CurrentUser, request, ct));
    }

    /// <summary>kind = Collaboration (users of the OU) | SME (subject matter experts).</summary>
    [HttpGet("candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Candidates([FromQuery] int? business, [FromQuery] int? ou, [FromQuery] string? kind, CancellationToken ct) =>
        Envelope(await approvals.CollaboratorsAsync(CurrentUser, business, ou, kind ?? "Collaboration", ct));
}
