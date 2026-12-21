using Microsoft.AspNetCore.Mvc;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>NFA attachments (stored in NFA_ATTACHEMENTS through the UPLOAD_FILE procedure).</summary>
public sealed class AttachmentsController(IAttachmentService attachments) : BaseApiController
{
    [HttpGet("api/nfa/documents/{documentNo}/attachments")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AttachmentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForDocument([FromRoute] string documentNo, CancellationToken ct) =>
        Envelope(await attachments.ListAsync(CurrentUser, DocumentNo(documentNo), ct));

    /// <summary>My uploads that are not yet linked to an NFA number.</summary>
    [HttpGet("api/attachments/temp")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AttachmentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Temp(CancellationToken ct) => Envelope(await attachments.ListAsync(CurrentUser, null, ct));

    /// <summary>Upload (multipart/form-data: file, description, documentNo?, kind? 0 attachment / 5 peer / 7 reply).</summary>
    [HttpPost("api/attachments")]
    [RequestSizeLimit(12 * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse<AttachmentDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload(IFormFile file, [FromForm] string description, [FromForm] string? documentNo, [FromForm] int kind, CancellationToken ct)
    {
        if (file is null) throw new BadRequestException("Please select a file and try again.");
        var no = string.IsNullOrWhiteSpace(documentNo) || documentNo == "new" ? null : DocumentNo(documentNo);
        var result = await attachments.UploadAsync(CurrentUser, file, description, no, kind, ct);
        return Created(result, "File uploaded successfully.");
    }

    [HttpGet("api/attachments/{id:long}/download")]
    [Produces("application/octet-stream", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Download([FromRoute] long id, CancellationToken ct)
    {
        var (content, type, name) = await attachments.DownloadAsync(CurrentUser, id, ct);
        return File(content, type, name);
    }

    [HttpDelete("api/attachments/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] long id, CancellationToken ct)
    {
        await attachments.DeleteAsync(CurrentUser, id, ct);
        return Envelope<object>(null, "Selected file has been deleted successfully");
    }
}
