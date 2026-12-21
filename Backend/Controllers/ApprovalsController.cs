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

    [HttpGet("{nfaId:long}/return-users")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReturnUsers([FromRoute] long nfaId, CancellationToken ct) => Envelope(await approvals.ReturnUsersAsync(CurrentUser, nfaId, ct));

    [HttpPost("{nfaId:long}/approve")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ApproveAsync(CurrentUser, nfaId, Normalise(request), ct));

    [HttpPost("{nfaId:long}/return")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Return([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ReturnAsync(CurrentUser, nfaId, Normalise(request), ct));

    [HttpPost("{nfaId:long}/reject")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject([FromRoute] long nfaId, [FromBody] ApprovalActionRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.RejectAsync(CurrentUser, nfaId, Normalise(request), ct));

    [HttpGet("forward-candidates")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CandidateDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForwardCandidates([FromQuery] string? documentNo, CancellationToken ct) =>
        Envelope(await approvals.ForwardCandidatesAsync(CurrentUser, string.IsNullOrWhiteSpace(documentNo) ? null : DocumentNo(documentNo), ct));

    /// <summary>Add additional approvers (AddAdditional_Approver).</summary>
    [HttpPost("{nfaId:long}/forward")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Forward([FromRoute] long nfaId, [FromBody] ForwardRequest request, CancellationToken ct) =>
        Envelope<object>(null, await approvals.ForwardAsync(CurrentUser, nfaId, request, ct));

    [HttpGet("tsm/{documentNo}/vendor-address")]
    [ProducesResponseType(typeof(ApiResponse<VendorAddressDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> VendorAddress([FromRoute] string documentNo, CancellationToken ct) =>
        Envelope(await approvals.GetVendorAddressAsync(DocumentNo(documentNo), ct));

    [HttpPut("tsm/{documentNo}/vendor-address")]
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
