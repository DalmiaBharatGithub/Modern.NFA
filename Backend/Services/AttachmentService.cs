using System.Data;
using System.Globalization;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// NFA_ATTACHEMENTS via the UPLOAD_FILE procedure (btnUpload_Click). Files are kept in the database exactly as before.
/// Uploads made before an NFA number exists are stored with NA_DOCUMENT_NO = '0' and linked on save / reply.
/// Rules: allowed extensions, file signature check, 10 MB per file, 10 MB total per NFA (gettotalFile_Size).
/// </summary>
public sealed class AttachmentService(IDbExecutor db, INfaDocumentService documents, NfaQueries queries, IOptions<AttachmentOptions> options) : IAttachmentService
{
    private readonly AttachmentOptions _opt = options.Value;

    public async Task<IReadOnlyList<AttachmentDto>> ListAsync(CurrentUser user, string? documentNo, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(documentNo) && !await documents.CanReadAsync(user, documentNo, ct))
            throw new ForbiddenException("You are not authorised to view these attachments.");
        return await db.QueryAsync(
            "SELECT A.NA_CODE, ROW_NUMBER() OVER (ORDER BY A.NA_CODE) SERIAL, A.NA_DOCUMENT_NO, A.NA_DOCUMENT_DESC, A.NA_DOCUMENT_FILE_NAME, A.NA_DOCUMENT_FILE_TYPE, " +
            "A.NA_DOCUMENT_FILE_SIZE, A.CR_LOGIN, A.CR_DATE, ISNULL(T.NFT_DESCRIPTION,'Attachment') NFT_DESCRIPTION " +
            "FROM NFA_ATTACHEMENTS A LEFT JOIN NFA_FILE_TYPE T ON A.NA_TYPE = T.NFT_CODE WHERE " +
            // Editing an NFA shows ONLY that NFA's attachments; a new NFA (no number yet) shows only this user's
            // staged ('0') uploads. The two cases are mutually exclusive so staged files never leak into a draft.
            "((@Doc IS NOT NULL AND LEN(LTRIM(RTRIM(A.NA_DOCUMENT_NO))) > 1 AND A.NA_DOCUMENT_NO = @Doc) " +
            " OR (@Doc IS NULL AND A.NA_DOCUMENT_NO = '0' AND A.NA_TYPE <> 3 AND A.CR_LOGIN = @Login)) " +
            "ORDER BY A.NA_CODE",
            r => new AttachmentDto(r.Long("NA_CODE"), r.Str("NA_DOCUMENT_NO"), r.Int("SERIAL"), r.Text("NA_DOCUMENT_DESC"), r.Str("NA_DOCUMENT_FILE_NAME"),
                r.Str("NA_DOCUMENT_FILE_TYPE"), r.Str("CR_LOGIN"), r.Date("CR_DATE"), Math.Round(r.Dec("NA_DOCUMENT_FILE_SIZE"), 2), r.Str("NFT_DESCRIPTION")),
            new DbParams().Add("Doc", string.IsNullOrWhiteSpace(documentNo) ? null : documentNo).Add("Login", user.UserName), ct: ct);
    }

    /// <summary>Discard the user's staged ('0') uploads that were never linked to an NFA. Called when a new NFA
    /// is started/reset so the attachment tab begins clean and old staged files don't leak into the next NFA.
    /// Only un-linked staging rows (NA_DOCUMENT_NO = '0', not yet saved) are removed — never a real NFA's files.</summary>
    public async Task DiscardPendingAsync(CurrentUser user, CancellationToken ct) =>
        await db.ExecuteAsync(
            "DELETE FROM NFA_ATTACHEMENTS WHERE NA_DOCUMENT_NO = '0' AND NA_TYPE <> 3 AND ISNULL(NA_TEMP_FLAG,0) = 0 AND CR_LOGIN = @Login",
            new { Login = user.UserName }, ct: ct);

    public async Task<AttachmentDto> UploadAsync(CurrentUser user, IFormFile file, string description, string? documentNo, int kind, CancellationToken ct)
    {
        if (kind is not (AttachmentType.Attachment or AttachmentType.PeerAttachment or AttachmentType.ReplyAttachment))
            throw new BadRequestException("Unknown attachment type.");
        description = (description ?? string.Empty).Trim();
        if (description.Length == 0) throw new BadRequestException("Please enter the attachment description and try again.");
        if (description.Length > 200) throw new BadRequestException("Attachment description must be 200 characters or fewer.");
        if (file.Length <= 0) throw new BadRequestException("Please select a file and try again.");

        var fileName = Path.GetFileName(file.FileName).Trim();
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (fileName.Length is 0 or > 200 || !_opt.AllowedExtensions.Contains(ext))
            throw new BadRequestException($"File type not allowed. Allowed: {string.Join(", ", _opt.AllowedExtensions)}.");
        var sizeMb = file.Length / 1024d / 1024d;
        if (sizeMb > _opt.MaxFileMb) throw new BadRequestException($"File size exceeds {_opt.MaxFileMb} MB.");

        // Draft attachments for an existing NFA go to that NFA; everything else is staged as '0'.
        var target = "0";
        if (kind == AttachmentType.Attachment && !string.IsNullOrWhiteSpace(documentNo) && !documentNo.Equals("new", StringComparison.OrdinalIgnoreCase))
        {
            var m = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
            // Attachments are frozen while the NFA is in approval, EXCEPT for the user it has been returned to: the initiator before
            // the resubmission, or an approver before the re-approval.
            var returnedToMe = Convert.ToInt32(await db.ExecuteScalarAsync(
                    "SELECT CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @Uid AND NFA_ACTION_FLAG = 1 AND NFA_CHANGE_MODE > 0) THEN 1 ELSE 0 END",
                    new { Doc = documentNo, Uid = user.UserId }, ct: ct) ?? 0) == 1;
            if (m.UserId != user.UserId && !returnedToMe) throw new ForbiddenException("Only the initiator can attach files to this NFA.");
            if (m.Status != DocStatus.Draft && !returnedToMe) throw new ConflictException("Attachments cannot be changed once the NFA is in approval.");
            target = documentNo;
        }

        var total = Convert.ToDouble(await db.ExecuteScalarAsync(
            "SELECT ISNULL(SUM(CAST(NA_DOCUMENT_FILE_SIZE AS DECIMAL(18,4))),0) FROM NFA_ATTACHEMENTS WHERE (LEN(LTRIM(RTRIM(NA_DOCUMENT_NO))) > 1 AND NA_DOCUMENT_NO = @Doc) " +
            "OR (NA_DOCUMENT_NO = '0' AND CR_LOGIN = @Login AND NA_TYPE = @Type)",
            new { Doc = string.IsNullOrWhiteSpace(documentNo) ? "-" : documentNo, Login = user.UserName, Type = kind }, ct: ct) ?? 0d, CultureInfo.InvariantCulture);
        if (total + sizeMb > _opt.MaxTotalMb) throw new BadRequestException($"Total attachment size exceeds {_opt.MaxTotalMb} MB for this NFA.");

        byte[] content;
        await using (var ms = new MemoryStream((int)file.Length))
        {
            await file.CopyToAsync(ms, ct);
            content = ms.ToArray();
        }
        if (!SignatureMatches(ext, content)) throw new BadRequestException("The file content does not match its extension.");

        var p = new DbParams()
            .Add("NA_DOCUMENT_NO", target).Add("NA_DOCUMENT_DESC", description).Add("NA_FILE", content, DbType.Binary, -1)
            .Add("NA_DOCUMENT_FILE_NAME", fileName).Add("NA_DOCUMENT_FILE_TYPE", ContentType(ext))
            .Add("NA_DOCUMENT_FILE_SIZE", sizeMb.ToString("0.0000", CultureInfo.InvariantCulture)).Add("NA_TEMP_FLAG", 0)
            .Add("CR_LOGIN", user.UserName).Add("NA_TYPE", kind.ToString(CultureInfo.InvariantCulture));
        await db.ExecuteScalarAsync("UPLOAD_FILE", p, CommandType.StoredProcedure, ct);

        var id = Convert.ToInt64(await db.ExecuteScalarAsync(
            "SELECT MAX(NA_CODE) FROM NFA_ATTACHEMENTS WHERE CR_LOGIN = @Login AND NA_DOCUMENT_NO = @Doc AND NA_DOCUMENT_FILE_NAME = @Name",
            new { Login = user.UserName, Doc = target, Name = fileName }, ct: ct) ?? 0);
        return new AttachmentDto(id, target, 0, description, fileName, ContentType(ext), user.UserName, DateTime.Now, (decimal)Math.Round(sizeMb, 2),
            kind == AttachmentType.Attachment ? "Attachment" : kind == AttachmentType.PeerAttachment ? "Peer Attachment" : "Reply Attachment");
    }

    public async Task<(byte[] Content, string ContentType, string FileName)> DownloadAsync(CurrentUser user, long id, CancellationToken ct)
    {
        var row = await db.QueryFirstOrDefaultAsync(
            "SELECT NA_DOCUMENT_NO, NA_DOCUMENT_FILE_NAME, NA_DOCUMENT_FILE_TYPE, CR_LOGIN, NA_FILE FROM NFA_ATTACHEMENTS WHERE NA_CODE = @Id",
            r => (Doc: r.Str("NA_DOCUMENT_NO"), Name: r.Str("NA_DOCUMENT_FILE_NAME"), Type: r.Str("NA_DOCUMENT_FILE_TYPE"), Owner: r.Str("CR_LOGIN"),
                  Bytes: r["NA_FILE"] as byte[] ?? []),
            new { Id = id }, ct: ct);
        if (row.Name is null) throw new NotFoundException("Attachment not found.");
        var mine = row.Owner.Equals(user.UserName, StringComparison.OrdinalIgnoreCase);
        // CR_LOGIN holds the display name, which two people can share: it decides only for files that are not linked to an NFA yet.
        if (row.Doc.Trim().Length <= 1 ? !mine : !await documents.CanReadAsync(user, row.Doc, ct))
            throw new ForbiddenException("You are not authorised to download this file.");
        var ext = Path.GetExtension(row.Name).TrimStart('.').ToLowerInvariant();
        return (row.Bytes, _opt.AllowedExtensions.Contains(ext) ? ContentType(ext) : "application/octet-stream", row.Name);
    }

    public async Task DeleteAsync(CurrentUser user, long id, CancellationToken ct)
    {
        var row = await db.QueryFirstOrDefaultAsync("SELECT NA_DOCUMENT_NO, CR_LOGIN FROM NFA_ATTACHEMENTS WHERE NA_CODE = @Id",
            r => (Doc: r.Str("NA_DOCUMENT_NO"), Owner: r.Str("CR_LOGIN")), new { Id = id }, ct: ct);
        if (row.Doc is null) throw new NotFoundException("Attachment not found.");
        if (!row.Owner.Equals(user.UserName, StringComparison.OrdinalIgnoreCase)) throw new ForbiddenException("Only the user who uploaded the file can delete it.");
        if (row.Doc.Trim().Length > 1)
        {
            if (!await documents.CanReadAsync(user, row.Doc, ct)) throw new ForbiddenException("You are not authorised to change the attachments of this NFA.");
            var m = await queries.MasterAsync(row.Doc, ct);
            if (m is not null && m.Status != DocStatus.Draft && Convert.ToInt32(await db.ExecuteScalarAsync(
                    "SELECT CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @Uid AND NFA_ACTION_FLAG = 1 AND NFA_CHANGE_MODE > 0) THEN 1 ELSE 0 END",
                    new { Doc = row.Doc, Uid = user.UserId }, ct: ct) ?? 0) == 0)
                throw new ConflictException("Attachments cannot be removed once the NFA is in approval.");
        }
        await db.ExecuteAsync("DELETE FROM NFA_ATTACHEMENTS WHERE NA_CODE = @Id AND CR_LOGIN = @Login", new { Id = id, Login = user.UserName }, ct: ct);
    }

    public static string ContentType(string ext) => ext switch
    {
        "pdf" => "application/pdf",
        "xls" => "application/vnd.ms-excel",
        "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "doc" => "application/msword",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "ppt" => "application/vnd.ms-powerpoint",
        "pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        "zip" => "application/zip",
        "rar" => "application/vnd.rar",
        _ => "application/octet-stream",
    };

    /// <summary>Magic-number check so a renamed executable cannot be stored as a "pdf".</summary>
    public static bool SignatureMatches(string ext, ReadOnlySpan<byte> b)
    {
        static bool Starts(ReadOnlySpan<byte> d, params byte[] sig) => d.Length >= sig.Length && d[..sig.Length].SequenceEqual(sig);
        return ext switch
        {
            "pdf" => Starts(b, 0x25, 0x50, 0x44, 0x46),
            "png" => Starts(b, 0x89, 0x50, 0x4E, 0x47),
            "jpg" or "jpeg" => Starts(b, 0xFF, 0xD8, 0xFF),
            "zip" or "docx" or "xlsx" or "pptx" => Starts(b, 0x50, 0x4B, 0x03, 0x04) || Starts(b, 0x50, 0x4B, 0x05, 0x06),
            "doc" or "xls" or "ppt" => Starts(b, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1),
            "rar" => Starts(b, 0x52, 0x61, 0x72, 0x21),
            _ => false,
        };
    }
}
