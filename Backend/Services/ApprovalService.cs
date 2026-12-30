using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// nfaApproval.aspx: inbox (getPendingApprovals_new), approve / return / reject (appService Process_*),
/// forward (AddAdditional_Approver), collaboration (generatePeer_Click) and TSM vendor address.
/// Database changes of each action run in one transaction; mails are queued after commit.
/// </summary>
public sealed class ApprovalService(
    IDbExecutor db, NfaQueries queries, IUserDirectory directory, INotificationService mail, IPushNotificationService push, IOptions<ApplicationOptions> app, ILogger<ApprovalService> logger) : IApprovalService
{
    private static readonly string[] VendorFields = ["txtVendor", "txtVendAddress1", "txtVendAddress2", "txtVendCity", "txtVendDist", "txtVendState", "txtVendPin", "txtMail", "txtMobile"];

    public async Task<IReadOnlyList<ApprovalItemDto>> SearchAsync(CurrentUser user, ApprovalSearchQuery q, CancellationToken ct)
    {
        var bucket = (q.Bucket ?? "PENDING").Trim().ToUpperInvariant();
        if (bucket is not ("PENDING" or "APPROVED" or "REJECTED" or "RETURNED" or "SEARCH")) throw new BadRequestException("Unknown approval bucket.");
        var top = bucket == "PENDING" ? string.Empty : "TOP(500)";   // shown 10 per page
        var opt = app.Value;
        var p = new DbParams().Add("Uid", user.UserId).Add("TsmType", opt.TsmUserTypeId).Add("TsmDoc", opt.TsmDocumentTypeId).Add("QtyField", opt.QuantityField);

        var where = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.DocumentNo))
        {
            // Legacy: full NFA number, or the running number (NDM_DOC_NUMBER).
            if (long.TryParse(q.DocumentNo.Trim(), out var num)) { where.Add("A.NDM_DOC_NUMBER = @Num"); p.Add("Num", num); }
            else { where.Add("A.NDM_DOCUMENT_NO = @Doc"); p.Add("Doc", q.DocumentNo.Trim()); }
        }
        if (q.FinancialYear is { Length: > 4 }) { where.Add("A.NDM_DOC_YEAR = @Fy"); p.Add("Fy", q.FinancialYear); }
        if (q.Month is > 0) { where.Add("DATEPART(m, B.NFA_RECEIVE_DATE) = @Mon"); p.Add("Mon", q.Month); }
        if (q.NfaType is > 0) { where.Add("D.FK_NDM_CODE = @NfaType"); p.Add("NfaType", q.NfaType); }
        if (q.DocumentType is > 0) { where.Add("D.NDT_CODE = @DocType"); p.Add("DocType", q.DocumentType); }
        if (q.OperatingUnit is > 0) { where.Add("A.NDM_OU = @Ou"); p.Add("Ou", q.OperatingUnit); }
        if (q.Department is > 0) { where.Add("A.NDM_PR_GROUP = @Dept"); p.Add("Dept", q.Department); }
        if (q.Proposal is { Length: > 0 }) { where.Add("A.NDM_PROPOSAL_TEXT LIKE @Prop ESCAPE '\\'"); p.Add("Prop", "%" + LookupService.EscapeLike(q.Proposal.Trim()) + "%"); }

        var sql =
            "SELECT * FROM (SELECT DISTINCT B.NFA_ID, A.NDM_DOCUMENT_NO, D.NDT_CODE, D.NDT_DESC, (SELECT TOP(1) TY.NDM_DESC FROM NFA_DOCTYP_MST TY WHERE TY.NDM_CODE = D.FK_NDM_CODE) NFA_TYPE, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR, A.NDM_PROPOSAL_COST, " +
            "A.NDM_CR_LOGIN, A.NDM_CR_DATE, B.NFA_RECEIVE_DATE, B.NFA_ACTION_FLAG, B.NFA_CHANGE_MODE, A.NDM_INITIALS, C.NB_DESC, A.NDM_BUSINESS, " +
            "ISNULL(E.NUM_HR_REPRESENTATION,0) NUM_HR_REPRESENTATION, E.NUM_USER_TYPE, " +
            "ISNULL((SELECT TOP(1) NDT_FIELD_VALUE FROM NFA_DOCUMENT_TRN B1 WHERE B1.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND B1.NDT_FIELD = 'selectedOU'), CAST(A.NDM_OU AS VARCHAR(20))) DOCOU, " +
            "ISNULL((SELECT TOP(1) NDT_FIELD_VALUE FROM NFA_DOCUMENT_TRN B1 WHERE B1.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND B1.NDT_FIELD = 'selectedPRG'), CAST(A.NDM_PR_GROUP AS VARCHAR(20))) DOCPR, " +
            "(SELECT TOP(1) NOU_OU_DESC FROM NFA_OPERATING_UNITS X WHERE X.NOU_CODE IN (SELECT (SELECT TOP(1) Data FROM dbo.splitString(NDT_FIELD_VALUE,',')) FROM NFA_DOCUMENT_TRN B1 " +
            "  WHERE B1.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND B1.NDT_FIELD = 'selectedOU' UNION ALL SELECT A.NDM_OU)) NOU_OU_DESC, " +
            "(SELECT TOP(1) X.DEP_NAME FROM NFA_V_DEPARTMENT X WHERE X.DEP_CODE IN (SELECT (SELECT TOP(1) Data FROM dbo.splitString(NDT_FIELD_VALUE,',')) FROM NFA_DOCUMENT_TRN B1 " +
            "  WHERE B1.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND B1.NDT_FIELD = 'selectedPRG' UNION ALL SELECT A.NDM_PR_GROUP)) DEP_NAME, " +
            "IIF(DATEDIFF(day, ISNULL(B.NFA_RECEIVE_DATE, A.NDM_CR_DATE), GETDATE()) > (SELECT TOP(1) NS_SLA_DAYS FROM NFA_SLA WHERE NS_LEVEL_ID = B.NFA_APPROVER_LEVEL), 'SLA Violated', '') SLA_TEXT, " +
            "(SELECT COUNT(1) FROM NFA_ATTACHEMENTS AT WHERE AT.NA_DOCUMENT_NO = A.NDM_DOCUMENT_NO) ATTACHMENTS, " +
            // Commercial documents show "Cost (Lacs) | Qty (MT)".
            "(SELECT TOP(1) CAST(Q.NDT_FIELD_VALUE AS NVARCHAR(100)) FROM NFA_DOCUMENT_TRN Q WHERE A.NDM_INITIALS = 'CC' AND Q.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND Q.NDT_FIELD = @QtyField) QUANTITY, " +
            "(CASE WHEN B.NFA_ACTION_FLAG = 1 THEN 'PENDING' WHEN B.NFA_ACTION_FLAG IN (2,9) THEN 'APPROVED' WHEN B.NFA_ACTION_FLAG = 5 THEN 'REJECTED' " +
            "  WHEN B.NFA_ACTION_FLAG = 0 AND EXISTS (SELECT 1 FROM NFA_ACTION_APPROVERS NAR WHERE NAR.NAA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND NAR.NAA_USER_ID = @Uid AND UPPER(ISNULL(NAR.NAA_ACTION,'')) LIKE '%RETURN%') THEN 'RETURNED' END) BUCKET " +
            "FROM NFA_DOCUMENT_MASTER A, NFA_FOR_APPROVAL B, NFA_BUSINESS C, NFA_DOCUMENT_TYPE D, NFA_USER_MASTER E " +
            "WHERE B.NFA_APPROVER_ID = E.NUM_USER_ID AND A.NDM_DOCUMENT_NO = B.NFA_DOCUMENT_NO AND A.NDM_BUSINESS = C.NB_CODE " +
            "AND A.NDM_DOCUMENT_TYPE = D.NDT_CODE AND B.NFA_APPROVER_ID = @Uid AND B.NFA_APPROVER_LEVEL > 0 " +
            "AND B.NFA_ACTION_FLAG IS NOT NULL AND (B.NFA_ACTION_FLAG <> 0 OR EXISTS (SELECT 1 FROM NFA_ACTION_APPROVERS NAR2 WHERE NAR2.NAA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND NAR2.NAA_USER_ID = @Uid AND UPPER(ISNULL(NAR2.NAA_ACTION,'')) LIKE '%RETURN%')) " + string.Concat(where.Select(w => "AND " + w + " ")) + ") Z " +
            (bucket == "SEARCH" ? string.Empty : "WHERE Z.BUCKET = @Bucket ") + "ORDER BY Z.NFA_RECEIVE_DATE DESC";
        p.Add("Bucket", bucket);
        sql = sql.Replace("SELECT * FROM (", $"SELECT {top} * FROM (");

        var today = DateTime.Today;
        var smeButton = PermissionRules.SmeButton(await directory.AccessFactsAsync(user.UserId, ct));   // Rule 3
        return await db.QueryAsync(sql, r => Map(r, today, opt, smeButton), p, ct: ct);
    }

    private static ApprovalItemDto Map(DbDataReader r, DateTime today, ApplicationOptions opt, bool smeButton)
    {
        var received = r.Date("NFA_RECEIVE_DATE");
        var created = r.Date("NDM_CR_DATE");
        int First(string v) => int.TryParse(v.Split(',')[0].Trim(), out var i) ? i : 0;
        return new ApprovalItemDto(
            r.Long("NFA_ID"), r.Str("NDM_DOCUMENT_NO"), r.Int("NDT_CODE"), r.Str("NDT_DESC"), r.Int("NFA_ACTION_FLAG"), r.Str("BUCKET"),
            r.Dec("NDM_PROPOSAL_COST"), r.Text("NDM_PROPOSAL_TEXT"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), created, received,
            r.Str("NDM_CR_LOGIN"), r.Str("NB_DESC"), r.Int("NDM_BUSINESS"), First(r.Str("DOCOU")), r.Str("NOU_OU_DESC"), First(r.Str("DOCPR")),
            r.Str("DEP_NAME"), Math.Max(0, (int)(today - (received ?? created ?? today).Date).TotalDays), r.Int("ATTACHMENTS"),
            r.Int("NUM_HR_REPRESENTATION") > 0, smeButton,
            opt.TsmUserTypeId > 0 && r.Int("NUM_USER_TYPE") == opt.TsmUserTypeId && r.Int("NDT_CODE") == opt.TsmDocumentTypeId,
            r.Str("NDM_INITIALS"), r.Int("NFA_CHANGE_MODE"), r.Str("SLA_TEXT"), r.Str("QUANTITY"),
            // The group of the document type (NFA_DOCTYP_MST); a type without a group shows its own name.
            r.Str("NFA_TYPE") is { Length: > 0 } type ? type : r.Str("NDT_DESC"));
    }

    public async Task<IReadOnlyList<OptionDto>> ReturnUsersAsync(CurrentUser user, long nfaId, CancellationToken ct)
    {
        var doc = await PendingDocumentAsync(db, user, nfaId, null, ct);
        return await ReturnCandidatesAsync(db, doc, user.UserId, ct);
    }

    private static async Task<List<OptionDto>> ReturnCandidatesAsync(IDbSession s, string documentNo, long userId, CancellationToken ct) =>
        // mstrSQL.getdocApprover: initiator + approvers below my level who have acted.
        (await s.QueryAsync(
            "SELECT DISTINCT A.NUM_USER_ID CODE, A.NUM_USER_NAME [DESC], B.NFA_APPROVER_LEVEL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B " +
            "WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG > 0 AND B.NFA_DOCUMENT_NO = @Doc AND B.NFA_APPROVER_LEVEL < " +
            "(SELECT TOP(1) X.NFA_APPROVER_LEVEL FROM NFA_FOR_APPROVAL X WHERE X.NFA_APPROVER_ID = @Uid AND X.NFA_DOCUMENT_NO = @Doc AND X.NFA_ACTION_FLAG = 1) " +
            "ORDER BY B.NFA_APPROVER_LEVEL",
            r => new OptionDto(r.Long("CODE"), r.Str("DESC")), new { Doc = documentNo, Uid = userId }, ct: ct)).DistinctBy(o => Convert.ToInt64(o.Value)).ToList();

    public async Task<string> ApproveAsync(CurrentUser user, long nfaId, ApprovalActionRequest req, CancellationToken ct)
    {
        var doc = req.DocumentNo.Trim();
        var comments = (req.Remarks ?? string.Empty).Trim();
        var outcome = await db.InTransactionAsync(async s =>
        {
            await PendingDocumentAsync(s, user, nfaId, doc, ct);
            if (await IsReturnedToAsync(s, nfaId, ct)) throw new ConflictException("This NFA was returned to you. Please use Re-Approve and answer the return text.");
            var next = await NfaDocumentService.NextApproverAsync(s, doc, ct);
            var lastRow = Convert.ToInt64(await s.ExecuteScalarAsync(
                "SELECT TOP(1) NFA_ID FROM NFA_FOR_APPROVAL WHERE (NFA_ACTION_FLAG <= 1 OR NFA_ACTION_FLAG IS NULL) AND NFA_APPROVER_LEVEL > 0 AND NFA_DOCUMENT_NO = @Doc ORDER BY NFA_APPROVER_LEVEL DESC",
                new { Doc = doc }, ct: ct) ?? 0);

            await NfaDocumentService.ActionComment(s, "Approve", user.UserId, comments, doc, ct);
            await UpdateReplyAsync(s, doc, comments, user.UserId, ct);
            // Compared by task, not by person: someone who is on two levels must not skip the approvers in between.
            var isFinal = lastRow == nfaId || next is null;
            await SetOwnRowAsync(s, doc, nfaId, user.UserId, isFinal ? DocStatus.FinalApproved : DocStatus.Approved, ct);
            if (!isFinal) await ActivateAsync(s, doc, next!.Value.NfaId, next.Value.ApproverId, changeMode: 0, ct);
            var wasReturned = await WasReturnedToAsync(s, doc, user.UserId, ct);
            await PrecloseReviewsAsync(s, doc, ct);
            await WorkflowAudit.LogAsync(s, doc, isFinal ? WorkflowAudit.FinalApproved : WorkflowAudit.Approved,
                isFinal ? $"Document fully approved by {user.UserName}; workflow completed." : $"Document approved by {user.UserName} and moved to the next approver.",
                user.UserId, user.UserId, isFinal ? (long?)null : next!.Value.ApproverId,
                prevStatus: "Under Approval", newStatus: isFinal ? "Approved" : "Under Approval", remarks: comments, stage: "Approval", ct: ct);
            return (isFinal, wasReturned, nextId: isFinal ? 0L : next!.Value.ApproverId);
        }, ct: ct);

        var cc = await IsCcAsync(doc, ct);
        var ctx = await mail.BuildContextAsync(doc, user.UserName, ct);
        if (outcome.isFinal)
            await mail.QueueAsync(cc ? "CC FINAL APPROVAL" : "NFA FINAL APPROVAL", doc, ctx, ct);
        else if (outcome.wasReturned)
        {
            await mail.QueueAsync(cc ? "CC RETURN REPLY" : "NFA RETURN REPLY", doc, ctx, ct);
            await db.ExecuteAsync("UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 3, NAA_REPLY = @Reply WHERE NAA_ACTIVE = 2 AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
                new DbParams().Add("Reply", comments, DbType.AnsiString, -1).Add("Doc", doc).Add("Uid", user.UserId), ct: ct);
        }
        else
            await mail.QueueAsync(cc ? "CC SUBMITTED FOR APPROVAL" : "NFA SUBMITTED FOR APPROVAL", doc, ctx, ct);

        if (outcome.isFinal)
            await PushAsync(doc, [], "", "", $"NFA# {doc} fully approved", $"Final approval given by {user.UserName}.", ct);
        else
            await PushAsync(doc, [outcome.nextId], $"NFA# {doc} awaiting your approval", $"{Short(ctx.ProposalText)} (approved by {user.UserName}).",
                $"NFA# {doc} approved", $"Approved by {user.UserName}; it has moved to the next approver.", ct);

        logger.LogInformation("NFA {Doc} approved by {User} (final: {Final})", doc, user.UserId, outcome.isFinal);
        return $"NFA# {doc} has been approved, communication has been sent to all receipents.";
    }

    public async Task<string> ReApproveAsync(CurrentUser user, long nfaId, ReApproveRequest r, CancellationToken ct)
    {
        var doc = (r.DocumentNo ?? string.Empty).Trim();
        var reply = ReviewText.Require(r.ReplyText, "reply to the return text");
        var m = await queries.MasterAsync(doc, ct) ?? throw new NotFoundException($"NFA# {doc} was not found.");
        var changes = ApproverChanges.Between(m, await queries.FieldsAsync(doc, ct), r);

        var answer = await db.InTransactionAsync(async s =>
        {
            await PendingDocumentAsync(s, user, nfaId, doc, ct);
            if (!await IsReturnedToAsync(s, nfaId, ct)) throw new ConflictException("This NFA was not returned to you. Please refresh the list.");
            await changes.ApplyAsync(s, doc, ct);
            var a = await ReturnFlow.AnswerAsync(s, doc, user, nfaId, reply, r.ResubmitToId, ct);
            await PrecloseReviewsAsync(s, doc, ct);
            await ReturnLog.AnsweredAsync(s, doc, ReturnLog.Reply, user.UserId, a, reply, ct);
            var changed = changes.Names.Count > 0 ? $" Changed: {string.Join(", ", changes.Names)}." : string.Empty;
            await WorkflowAudit.LogAsync(s, doc, a.Next is null ? WorkflowAudit.FinalApproved : WorkflowAudit.Resubmitted, $"Document re-approved by {user.UserName}{a.Describe()}{changed}",
                user.UserId, user.UserId, a.Next?.ApproverId, prevStatus: "Returned", newStatus: a.Next is null ? "Approved" : "Under Approval", remarks: reply, stage: "Re-approve", ct: ct);
            return a;
        }, ct: ct);

        var cc = await IsCcAsync(doc, ct);
        var ctx = await mail.BuildContextAsync(doc, user.UserName, ct);
        if (answer.Next is null)
            await mail.QueueAsync(cc ? "CC FINAL APPROVAL" : "NFA FINAL APPROVAL", doc, ctx, ct);
        else
            await mail.QueueAsync(cc ? "CC RETURN REPLY" : "NFA RETURN REPLY", doc, ctx with { ReturnReply = reply }, ct);
        await db.ExecuteAsync("UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 3, NAA_REPLY = @Reply WHERE NAA_ACTIVE = 2 AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
            new DbParams().Add("Reply", reply, DbType.AnsiString, -1).Add("Doc", doc).Add("Uid", user.UserId), ct: ct);
        if (answer.Next is { } next)
            await PushAsync(doc, [next.ApproverId], $"NFA# {doc} awaiting your approval", $"{user.UserName} answered the return: {Short(reply)}",
                $"NFA# {doc} re-approved", $"{user.UserName} answered the return; it is with {answer.NextName}.", ct);
        logger.LogInformation("NFA {Doc} re-approved by {User}, next {Next}, changed {Count} field(s)", doc, user.UserId, answer.Next?.ApproverId, changes.Names.Count);
        return $"NFA# {doc} has been re-approved{(answer.NextName.Length > 0 ? $" and sent to {answer.NextName}" : string.Empty)}.";
    }

    public async Task<string> ReturnAsync(CurrentUser user, long nfaId, ApprovalActionRequest req, CancellationToken ct)
    {
        var doc = req.DocumentNo.Trim();
        var comments = ReviewText.Require(req.Remarks, "return text");
        if (req.ReturnToUserId is not > 0) throw new BadRequestException("Please select the user to return to and try again.");
        var returnTo = req.ReturnToUserId.Value;

        await db.InTransactionAsync(async s =>
        {
            await PendingDocumentAsync(s, user, nfaId, doc, ct);
            var allowed = await ReturnCandidatesAsync(s, doc, user.UserId, ct);
            if (!allowed.Any(o => Convert.ToInt64(o.Value) == returnTo)) throw new BadRequestException("The NFA can only be returned to the initiator or an earlier approver.");

            await NfaDocumentService.ActionComment(s, "Return", user.UserId, comments, doc, ct);

            // Requirement 4: close the previously active return entry (if any) before creating the new one,
            // within this transaction. Historical rows are preserved; only their status/closure fields change.
            const string closeMsg = "This return entry has been closed automatically because a new return action was initiated for this document. Please refer to the latest return entry for current instructions.";
            var prior = await s.QueryAsync(
                "SELECT NAA_CODE, NAA_USER_ID, NAA_RETURN_TO FROM NFA_ACTION_APPROVERS " +
                "WHERE NAA_DOCUMENT_NO = @Doc AND ISNULL(NAA_RETURN_STATUS,'') = 'ACTIVE'",
                r => (Code: r.Long("NAA_CODE"), By: r.Long("NAA_USER_ID"), To: r.Long("NAA_RETURN_TO")),
                new { Doc = doc }, ct: ct);
            foreach (var p in prior)
            {
                await s.ExecuteAsync(
                    "UPDATE NFA_ACTION_APPROVERS SET NAA_RETURN_STATUS = 'CLOSED', NAA_CLOSED_DATE = GETDATE(), NAA_CLOSE_MSG = @Msg WHERE NAA_CODE = @Code",
                    new DbParams().Add("Msg", closeMsg, DbType.AnsiString, -1).Add("Code", p.Code), ct: ct);
                await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.ReturnClosed,
                    "Previous return entry automatically closed because a new return action was initiated.",
                    user.UserId, p.By, p.To, prevStatus: "Active", newStatus: "Closed", remarks: closeMsg, stage: "Return", returnEntryId: p.Code, ct: ct);
            }

            // Create the new return entry (active) and capture its id.
            var newEntryId = Convert.ToInt64(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_ACTION_APPROVERS (NAA_USER_ID, NAA_ACTION, NAA_DATE, NAA_ACTIVE, NAA_DOCUMENT_NO, NAA_INITIATOR_TEXT, NAA_REPLY, NAA_RETURN_TO, NAA_ACT_ACTION, NAA_RETURN_STATUS) " +
                "VALUES (@Uid, 'RETURN TO APPROVER', GETDATE(), 0, @Doc, @Text, '', @To, 'RETURN TO APPROVER', 'ACTIVE'); SELECT CAST(SCOPE_IDENTITY() AS BIGINT)",
                new DbParams().Add("Uid", user.UserId).Add("Doc", doc).Add("Text", comments, DbType.AnsiString, -1).Add("To", returnTo), ct: ct) ?? 0);

            await s.ExecuteAsync(
                "UPDATE NFA_FOR_APPROVAL SET NFA_RECEIVE_DATE = NULL, NFA_ACTION_DATE = NULL, NFA_ACTION_FLAG = 0, NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id AND NFA_APPROVER_ID = @Uid",
                new { Doc = doc, Id = nfaId, Uid = user.UserId }, ct: ct);
            var returnRow = Convert.ToInt64(await s.ExecuteScalarAsync(
                // Someone who is the creator and the first approver gets the document back as creator (level 0).
                "SELECT TOP(1) NFA_ID FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @To AND NFA_ACTION_FLAG > 0 ORDER BY CASE WHEN NFA_APPROVER_LEVEL = 0 THEN 0 ELSE 1 END, NFA_ID DESC", new { Doc = doc, To = returnTo }, ct: ct) ?? 0);
            await ActivateAsync(s, doc, returnRow, returnTo, changeMode: 1, ct);

            await ReturnLog.ReturnedAsync(s, doc, user.UserId, returnTo, comments, newEntryId, ct);

            // Audit: returned + new return entry created (plain English, with correct recipient).
            var isToCreator = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc AND NDM_USER_ID = @To", new { Doc = doc, To = returnTo }, ct: ct) ?? 0) > 0;
            await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.Returned,
                isToCreator ? $"Document returned by {user.UserName} to the creator with remarks." : $"Document returned by {user.UserName} to an earlier approver with remarks.",
                user.UserId, user.UserId, returnTo, prevStatus: "Under Approval", newStatus: "Returned", remarks: comments, stage: "Return", returnEntryId: newEntryId, ct: ct);
            await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.ReturnCreated,
                isToCreator ? "A new return entry was created and assigned to the creator." : "A new return entry was created and assigned to an earlier approver.",
                user.UserId, user.UserId, returnTo, newStatus: "Active", stage: "Return", returnEntryId: newEntryId, ct: ct);
            return true;
        }, ct: ct);

        var ctx = await mail.BuildContextAsync(doc, user.UserName, ct);
        await mail.QueueAsync(await IsCcAsync(doc, ct) ? "CC RETURN" : "NFA RETURN", doc, ctx with { UserComments = comments }, ct);
        await PushAsync(doc, [returnTo], $"NFA# {doc} returned to you", $"{user.UserName} returned it: {Short(comments)}",
            $"NFA# {doc} returned", $"{user.UserName} returned it: {Short(comments)}", ct);
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 1 WHERE NAA_ACTIVE = 0 AND NAA_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct);
            await PrecloseReviewsAsync(s, doc, ct);
            return true;
        }, ct: ct);
        logger.LogInformation("NFA {Doc} returned by {User} to {To}", doc, user.UserId, returnTo);
        return $"NFA# {doc} has been returned, communication has been sent to all receipents.";
    }

    public async Task<string> RejectAsync(CurrentUser user, long nfaId, ApprovalActionRequest req, CancellationToken ct)
    {
        var doc = req.DocumentNo.Trim();
        var comments = (req.Remarks ?? string.Empty).Trim();
        if (comments.Length == 0) throw new BadRequestException("Please put your comments here and try again.");
        await db.InTransactionAsync(async s =>
        {
            await PendingDocumentAsync(s, user, nfaId, doc, ct);
            await NfaDocumentService.ActionComment(s, "Reject", user.UserId, comments, doc, ct);
            await s.ExecuteAsync(
                "INSERT INTO NFA_ACTION_APPROVERS (NAA_USER_ID, NAA_ACTION, NAA_DATE, NAA_ACTIVE, NAA_DOCUMENT_NO, NAA_INITIATOR_TEXT, NAA_REPLY, NAA_RETURN_TO, NAA_ACT_ACTION) " +
                "VALUES (@Uid, 'REJECT', GETDATE(), 3, @Doc, @Text, '', 0, 'REJECT')",
                new DbParams().Add("Uid", user.UserId).Add("Doc", doc).Add("Text", comments, DbType.AnsiString, -1), ct: ct);
            await SetOwnRowAsync(s, doc, nfaId, user.UserId, DocStatus.Rejected, ct);
            await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.Rejected,
                $"Document rejected by {user.UserName}.",
                user.UserId, user.UserId, prevStatus: "Under Approval", newStatus: "Rejected", remarks: comments, stage: "Approval", ct: ct);
            return true;
        }, ct: ct);

        var ctx = await mail.BuildContextAsync(doc, user.UserName, ct);
        await mail.QueueAsync("NFA REJECT", doc, ctx with { UserComments = comments, ReturnReply = comments, PeerComments = comments }, ct);
        await PushAsync(doc, [], "", "", $"NFA# {doc} rejected", $"{user.UserName} rejected it: {Short(comments)}", ct);
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 1 WHERE NAA_ACTIVE = 0 AND NAA_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct);
            await PrecloseReviewsAsync(s, doc, ct);
            return true;
        }, ct: ct);
        logger.LogInformation("NFA {Doc} rejected by {User}", doc, user.UserId);
        return $"NFA# {doc} has been rejected, communication has been sent to all receipents.";
    }

    public async Task<IReadOnlyList<CandidateDto>> ForwardCandidatesAsync(CurrentUser user, string? documentNo, CancellationToken ct)
    {
        var docType = 0;
        if (!string.IsNullOrWhiteSpace(documentNo)) docType = (await queries.MasterAsync(documentNo, ct))?.DocType ?? 0;
        if (docType == 14)
        {
            // mstrSQL.getApprover_CC
            return await db.QueryAsync(
                "SELECT DISTINCT B.NUM_USER_ID, B.NUM_USER_NAME, B.NUM_USER_CODE, C.NUT_DESC FROM NFA_CC_APPROVERS A, NFA_USER_MASTER B, NFA_USER_TYPE C " +
                "WHERE A.NCA_USER_ID = B.NUM_USER_ID AND A.NCA_ROLE_ID = C.NUT_CODE AND A.NCA_ACTIVE > 0 ORDER BY B.NUM_USER_NAME",
                r => new CandidateDto(r.Long("NUM_USER_ID"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_CODE"), r.Str("NUT_DESC")), ct: ct);
        }
        return await NfaDocumentService.ApproverCandidatesQuery(db, user.BusinessId, user.OuId, user.PrgId, ct);
    }

    public async Task<string> ForwardAsync(CurrentUser user, long nfaId, ForwardRequest req, CancellationToken ct)
    {
        var doc = await PendingDocumentAsync(db, user, nfaId, null, ct);
        var master = await queries.MasterAsync(doc, ct) ?? throw new NotFoundException($"NFA# {doc} was not found.");
        if (req.Approvers.Select(a => a.Lvl).Distinct().Count() != req.Approvers.Count) throw new BadRequestException("Approval levels must be unique.");
        if (req.Approvers.Any(a => a.Id == user.UserId || a.Id == master.UserId)) throw new BusinessRuleException("The initiator and you cannot be added as approvers.");

        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("DELETE FROM NFA_CUSTOME_ROUTING WHERE NCR_ACTIVE = 0 AND NCR_CR_LOGIN = @Login", new { Login = user.UserName }, ct: ct);
            foreach (var a in req.Approvers.OrderBy(a => a.Lvl))
            {
                var n = await s.ExecuteAsync(
                    "INSERT INTO NFA_CUSTOME_ROUTING (NCR_BUSINESS, NCR_OU, NCR_PRG, NCR_DOC_TYPE, NCR_LEVEL, NCR_AMOUNT, NCR_APPROVER_ID, NCR_ACTIVE, NCR_CR_DATE, NCR_CR_LOGIN, NCR_DOCUMENT_NO) " +
                    "SELECT TOP(1) NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, @DocType, @Lvl, 0, NUM_USER_ID, 0, GETDATE(), @Login, @Doc FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id AND NUM_USER_ACTIVE = 1",
                    new { DocType = a.Doc > 0 ? a.Doc : master.DocType, Lvl = a.Lvl, Login = user.UserName, Doc = doc, Id = a.Id }, ct: ct);
                if (n == 0) throw new BadRequestException($"Approver {a.Id} is not an active user.");
            }
            if (master.DocType == app.Value.TsmDocumentTypeId)
                await s.ExecuteScalarAsync("ADD_RELEASE_STRATEGY", new DbParams().Add("NDM_DOCUMENT_NO", doc).Add("CREATOR_NM", user.UserName), CommandType.StoredProcedure, ct);
            return true;
        }, ct: ct);
        return "NFA forwarded successfully";
    }

    public async Task<IReadOnlyList<OptionDto>> CollaboratorsAsync(CurrentUser user, int? business, int? ou, string kind, CancellationToken ct)
    {
        if (string.Equals(kind, "SME", StringComparison.OrdinalIgnoreCase))
            // SME Review reviewer pool: SME flag = Yes.
            return await db.QueryAsync($"SELECT NUM_USER_ID CODE, NUM_USER_NAME [DESC] FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 AND {PermissionRules.FlagOnSql("NUM_SME_FLAG")} ORDER BY NUM_USER_NAME",
                r => new OptionDto(r.Long("CODE"), r.Str("DESC")), ct: ct);
        // getBApprover (collaboration): active users of the OU + universal approvers of the business.
        return await db.QueryAsync(
            "SELECT DISTINCT NUM_USER_ID CODE, NUM_USER_NAME [DESC] FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 AND NUM_USER_BUSINESS = @B " +
            "AND (NUM_USER_OU = @O OR NUM_UNIVERSAL_APVR = 1) AND NUM_USER_ID <> @Uid ORDER BY NUM_USER_NAME",
            r => new OptionDto(r.Long("CODE"), r.Str("DESC")), new { B = business ?? user.BusinessId, O = ou ?? user.OuId, Uid = user.UserId }, ct: ct);
    }

    public async Task<string> CollaborateAsync(CurrentUser user, CollaborationRequest req, CancellationToken ct)
    {
        var doc = req.DocumentNo.Trim();
        var pending = Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @Uid AND NFA_ACTION_FLAG = 1",
            new { Doc = doc, Uid = user.UserId }, ct: ct) ?? 0);
        if (pending == 0) throw new ForbiddenException("Collaboration can be raised only while the NFA is pending with you.");
        if (string.Equals(req.Kind, "SME", StringComparison.OrdinalIgnoreCase) && !PermissionRules.SmeButton(await directory.AccessFactsAsync(user.UserId, ct)))
            throw new ForbiddenException("Only an SME initiator can request an SME review.");
        if (!string.Equals(req.Kind, "SME", StringComparison.OrdinalIgnoreCase) && !PermissionRules.CanAccess(await directory.AccessFactsAsync(user.UserId, ct), ApprovalButtons.Collaboration))
            throw new ForbiddenException("You do not have authorisation for Collaboration. Please contact the administrator.");
        var remark = req.Remark.Trim();
        if (remark.Length == 0) throw new BadRequestException("Please put your comments and try again.");
        var users = req.UserIds.Where(u => u > 0 && u != user.UserId).Distinct().ToList();
        if (users.Count == 0) throw new BadRequestException("Please select one/more receipent(s) and try again.");

        var qid = await db.InTransactionAsync(async s =>
        {
            var q = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT ISNULL(MAX(NPR_QEST_ID),0) + 1 FROM NFA_PEER_REVIEW WITH (UPDLOCK, HOLDLOCK) WHERE NPR_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct));
            var isSme = string.Equals(req.Kind, "SME", StringComparison.OrdinalIgnoreCase);
            var p = new DbParams().Add("Doc", doc).Add("Q", q).Add("Uid", user.UserId).Add("Remark", remark, DbType.AnsiString, -1)
                .Add("Kind", isSme ? 1 : 0).Add("Url", $"{app.Value.SiteAddress.TrimEnd('/')}/{(isSme ? "sme-review" : "review")}");
            var ids = p.AddList("U", users);
            // NPR_KIND: 0 = Collaboration / Peer, 1 = SME Review (separates the SME Review menu from Peer Review).
            var n = await s.ExecuteAsync(
                "INSERT INTO NFA_PEER_REVIEW (NPR_DOCUMENT_NO, NPR_QEST_ID, NPR_INITIATOR_ID, NPR_REVIEWER_ID, NPR_INITIATOR_COMMENTS, NPR_REVIEWER_COMMENTS, NPR_PEER_URL, NPR_INIT_DATE, NPR_KIND) " +
                $"SELECT @Doc, @Q, @Uid, NUM_USER_ID, @Remark, NULL, @Url, GETDATE(), @Kind FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 AND NUM_USER_ID IN ({ids})", p, ct: ct);
            if (n != users.Count) throw new BadRequestException("One or more selected users are not active. Please refresh and try again.");
            await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.PeerRemark,
                $"{(string.Equals(req.Kind, "SME", StringComparison.OrdinalIgnoreCase) ? "SME review" : "Peer review")} requested by {user.UserName} for {users.Count} reviewer(s).",
                user.UserId, stage: isSme ? "SME review" : "Peer review", remarks: remark, questionId: q, ct: ct);
            return q;
        }, ct: ct);

        var ctx = await mail.BuildContextAsync(doc, user.UserName, ct);
        await mail.QueueAsync("NFA PEER REVIEW", doc, ctx with { UserComments = remark }, ct);
        logger.LogInformation("{Kind} {Doc}/{Qid} raised by {User} to {Count} user(s)", req.Kind, doc, qid, user.UserId, users.Count);
        return $"{(string.Equals(req.Kind, "SME", StringComparison.OrdinalIgnoreCase) ? "SME consultation" : "Collaboration")} request sent to {users.Count} user(s).";
    }

    public async Task<VendorAddressDto> GetVendorAddressAsync(string documentNo, CancellationToken ct)
    {
        var p = new DbParams().Add("Doc", documentNo);
        var names = p.AddList("F", VendorFields);
        var rows = await db.QueryAsync($"SELECT NDT_FIELD, NDT_FIELD_VALUE FROM NFA_DOCUMENT_TRN WHERE NDT_DOCUMENT_NUMBER = @Doc AND NDT_FIELD IN ({names})",
            r => (r.Str("NDT_FIELD"), r.Str("NDT_FIELD_VALUE").Replace('^', '\'')), p, ct: ct);
        var d = rows.ToDictionary(x => x.Item1, x => x.Item2);
        string V(string k) => d.TryGetValue(k, out var v) ? v : string.Empty;
        return new VendorAddressDto(V("txtVendor"), V("txtVendAddress1"), V("txtVendAddress2"), V("txtVendCity"), V("txtVendDist"),
            V("txtVendState"), V("txtVendPin"), V("txtMail"), V("txtMobile"));
    }

    public async Task<string> UpdateVendorAddressAsync(CurrentUser user, string documentNo, VendorAddressPayload v, CancellationToken ct)
    {
        var opt = app.Value;
        var allowed = Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_USER_MASTER A, NFA_DOCUMENT_MASTER D, NFA_FOR_APPROVAL E WHERE D.NDM_DOCUMENT_NO = E.NFA_DOCUMENT_NO AND A.NUM_USER_ID = E.NFA_APPROVER_ID " +
            "AND A.NUM_USER_ID = @Uid AND D.NDM_DOCUMENT_NO = @Doc AND A.NUM_USER_TYPE = @TsmType AND D.NDM_DOCUMENT_TYPE = @TsmDoc AND E.NFA_ACTION_FLAG = 1",
            new { Uid = user.UserId, Doc = documentNo, TsmType = opt.TsmUserTypeId, TsmDoc = opt.TsmDocumentTypeId }, ct: ct) ?? 0);
        if (allowed == 0) throw new ForbiddenException("Vendor address can be updated only by the TSM approver while the NFA is pending with you.");

        var values = new (string, string?)[]
        {
            ("txtVendor", v.Vendor), ("txtVendAddress1", v.Address1), ("txtVendAddress2", v.Address2), ("txtVendCity", v.City),
            ("txtVendDist", v.District), ("txtVendState", v.State), ("txtVendPin", v.Pincode), ("txtMail", v.Email), ("txtMobile", v.Mobile),
        };
        await db.InTransactionAsync(async s =>
        {
            var p = new DbParams().Add("Doc", documentNo);
            var names = p.AddList("F", VendorFields);
            await s.ExecuteAsync($"DELETE FROM NFA_DOCUMENT_TRN WHERE NDT_DOCUMENT_NUMBER = @Doc AND NDT_FIELD IN ({names})", p, ct: ct);
            foreach (var (f, val) in values)
                await s.ExecuteAsync("INSERT INTO NFA_DOCUMENT_TRN (NDT_DOCUMENT_NUMBER, NDT_FIELD, NDT_FIELD_VALUE) VALUES (@Doc, @F, @V)",
                    new DbParams().Add("Doc", documentNo).Add("F", f).Add("V", (val ?? string.Empty).Trim()), ct: ct);
            return true;
        }, ct: ct);
        return "Vendor address updated successfully, Please may proceed with approving/returning the document";
    }

    // ---- helpers ----

    /// <summary>Returns the document number of an approval row that is pending (flag 1) with the user; 404/409 otherwise.</summary>
    private static async Task<string> PendingDocumentAsync(IDbSession s, CurrentUser user, long nfaId, string? expectedDoc, CancellationToken ct)
    {
        var row = await s.QueryFirstOrDefaultAsync(
            "SELECT NFA_DOCUMENT_NO, ISNULL(NFA_ACTION_FLAG,0) NFA_ACTION_FLAG FROM NFA_FOR_APPROVAL WITH (UPDLOCK, ROWLOCK) WHERE NFA_ID = @Id AND NFA_APPROVER_ID = @Uid",
            r => (Doc: r.Str("NFA_DOCUMENT_NO"), Flag: r.Int("NFA_ACTION_FLAG")), new { Id = nfaId, Uid = user.UserId }, ct: ct);
        if (row.Doc is null) throw new NotFoundException("Approval task not found.");
        if (expectedDoc is not null && !row.Doc.Equals(expectedDoc, StringComparison.OrdinalIgnoreCase)) throw new BadRequestException("The NFA number does not match the approval task.");
        if (row.Flag != 1) throw new ConflictException("This NFA is no longer pending with you. Please refresh the list.");
        return row.Doc;
    }

    /// <summary>NFA_CHANGE_MODE 1 = the document came to this approver through a return.</summary>
    private static async Task<bool> IsReturnedToAsync(IDbSession s, long nfaId, CancellationToken ct) =>
        Convert.ToInt32(await s.ExecuteScalarAsync("SELECT ISNULL(NFA_CHANGE_MODE, 0) FROM NFA_FOR_APPROVAL WHERE NFA_ID = @Id", new { Id = nfaId }, ct: ct) ?? 0) > 0;

    private static Task UpdateReplyAsync(IDbSession s, string doc, string reply, long userId, CancellationToken ct) =>
        s.ExecuteAsync(
            "UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 2, NAA_REPLY = @Reply, NAA_ACTION = 'INITIATOR', NAA_REPLY_DATE = GETDATE(), NAA_ATTACHMENT_ID = 0 " +
            "WHERE NAA_ACTIVE = 1 AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
            new DbParams().Add("Reply", reply, DbType.AnsiString, -1).Add("Doc", doc).Add("Uid", userId), ct: ct);

    private static Task SetOwnRowAsync(IDbSession s, string doc, long nfaId, long userId, int flag, CancellationToken ct) =>
        s.ExecuteAsync("UPDATE NFA_FOR_APPROVAL SET NFA_ACTION_DATE = GETDATE(), NFA_ACTION_FLAG = @Flag, NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id AND NFA_APPROVER_ID = @Uid",
            new { Flag = flag, Doc = doc, Id = nfaId, Uid = userId }, ct: ct);

    private static Task ActivateAsync(IDbSession s, string doc, long nfaId, long approverId, int changeMode, CancellationToken ct) =>
        s.ExecuteAsync("UPDATE NFA_FOR_APPROVAL SET NFA_RECEIVE_DATE = GETDATE(), NFA_ACTION_DATE = NULL, NFA_ACTION_FLAG = 1, NFA_CHANGE_MODE = @Mode WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id AND NFA_APPROVER_ID = @Aid",
            new { Mode = changeMode, Doc = doc, Id = nfaId, Aid = approverId }, ct: ct);

    private static async Task<bool> WasReturnedToAsync(IDbSession s, string doc, long userId, CancellationToken ct) =>
        Convert.ToInt32(await s.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_ACTION_APPROVERS WHERE NAA_ACTIVE IN (1,2) AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
            new { Doc = doc, Uid = userId }, ct: ct) ?? 0) > 0;

    internal static Task PrecloseReviewsAsync(IDbSession s, string doc, CancellationToken ct) =>
        s.ExecuteAsync("UPDATE NFA_PEER_REVIEW SET NPR_REVIEWER_COMMENTS = 'Review pre-closure occurred !!', NPR_REVIEW_DATE = GETDATE(), NPR_TASK_STATUS = 2 " +
                       "WHERE (NPR_TASK_STATUS = 0 OR NPR_TASK_STATUS IS NULL) AND NPR_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct);

    private async Task<bool> IsCcAsync(string doc, CancellationToken ct) =>
        string.Equals(Convert.ToString(await db.ExecuteScalarAsync("SELECT TOP(1) NDM_INITIALS FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct))?.Trim(), "CC", StringComparison.OrdinalIgnoreCase);

    /// <summary>Firebase push after the action is committed: the given users get one message, the NFA creator (if not already one of them) gets another.</summary>
    private async Task PushAsync(string doc, IReadOnlyList<long> recipients, string recipientTitle, string recipientBody,
        string creatorTitle, string creatorBody, CancellationToken ct)
    {
        if (!push.Enabled) return;
        try
        {
            var creator = Convert.ToInt64(await db.ExecuteScalarAsync("SELECT TOP(1) NDM_USER_ID FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc", new { Doc = doc }, ct: ct) ?? 0);
            var others = recipients.Where(r => r > 0).ToList();
            if (others.Count > 0) await push.NotifyAsync(others, recipientTitle, recipientBody, "approvals", ct);
            if (creator > 0 && !others.Contains(creator)) await push.NotifyAsync([creator], creatorTitle, creatorBody, "dashboard", ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Push for NFA {Doc} failed", doc); }
    }

    private static string Short(string? text)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text ?? string.Empty, "<[^>]*>", " ");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
        return t.Length <= 120 ? t : t[..117] + "...";
    }
}
