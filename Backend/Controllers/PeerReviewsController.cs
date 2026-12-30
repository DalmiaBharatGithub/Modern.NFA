using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Peer reviews assigned to me (mpReview.aspx) and replies (F16551818522523).</summary>
[Route("api/peer-reviews")]
[FormPermission(Forms.PeerReview, Forms.SmeReview)]
public sealed class PeerReviewsController(IPeerReviewService reviews) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PeerReviewDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine([FromQuery] PeerReviewQuery query, CancellationToken ct) => Envelope(await reviews.MineAsync(CurrentUser, query, ct));

    [HttpGet("{documentNo}/{questionId:int}/can-reply")]
    [ProducesResponseType(typeof(ApiResponse<CanReplyDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CanReply([FromRoute] string documentNo, [FromRoute] int questionId, CancellationToken ct) =>
        Envelope(await reviews.CanReplyAsync(CurrentUser, DocumentNo(documentNo), questionId, ct));

    [HttpPost("{documentNo}/{questionId:int}/reply")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reply([FromRoute] string documentNo, [FromRoute] int questionId, [FromBody] PeerReplyRequest request, CancellationToken ct) =>
        Envelope<object>(null, await reviews.ReplyAsync(CurrentUser, DocumentNo(documentNo), questionId, request.Comment, ct));
}
