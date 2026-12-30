using System.Data;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>mpReview.aspx + F16551818522523 (peer reply): reviews assigned to me, reply once, pre-closed reviews are read-only.</summary>
public sealed class PeerReviewService(IDbExecutor db, INotificationService mail, ILogger<PeerReviewService> logger) : IPeerReviewService
{
    public async Task<IReadOnlyList<PeerReviewDto>> MineAsync(CurrentUser user, PeerReviewQuery q, CancellationToken ct)
    {
        var p = new DbParams().Add("Uid", user.UserId);
        var where = new List<string>();
        switch (q.Status)
        {
            case 0: where.Add("ISNULL(P.NPR_TASK_STATUS,0) = 0"); break;
            case 1: where.Add("P.NPR_TASK_STATUS = 1"); break;
            case 2: where.Add("P.NPR_TASK_STATUS = 2"); break;
        }
        // Kind: separate the SME Review menu (1) from Peer Review / Collaboration (0); null = all (legacy callers).
        if (q.Kind is 1) where.Add("ISNULL(P.NPR_KIND,0) = 1");
        else if (q.Kind is 0) where.Add("ISNULL(P.NPR_KIND,0) = 0");
        if (q.QuestionId is > 0) { where.Add("P.NPR_QEST_ID = @Qid"); p.Add("Qid", q.QuestionId); }
        if (!string.IsNullOrWhiteSpace(q.DocumentNo)) { where.Add("P.NPR_DOCUMENT_NO LIKE @Doc ESCAPE '\\'"); p.Add("Doc", "%" + LookupService.EscapeLike(q.DocumentNo.Trim()) + "%"); }
        if (!string.IsNullOrWhiteSpace(q.Proposal)) { where.Add("D.NDM_PROPOSAL_TEXT LIKE @Prop ESCAPE '\\'"); p.Add("Prop", "%" + LookupService.EscapeLike(q.Proposal.Trim()) + "%"); }
        if (q.FinancialYear is { Length: > 4 }) { where.Add("D.NDM_DOC_YEAR = @Fy"); p.Add("Fy", q.FinancialYear); }
        if (q.NfaType is > 0) { where.Add("T.FK_NDM_CODE = @NfaType"); p.Add("NfaType", q.NfaType); }
        if (q.DocumentType is > 0) { where.Add("D.NDM_DOCUMENT_TYPE = @DocType"); p.Add("DocType", q.DocumentType); }
        if (q.OperatingUnit is > 0) { where.Add("D.NDM_OU = @Ou"); p.Add("Ou", q.OperatingUnit); }
        if (q.Department is > 0) { where.Add("D.NDM_PR_GROUP = @Dept"); p.Add("Dept", q.Department); }

        // Legacy getReviews shows the latest 50; filters extend to 200.
        var top = where.Count == 0 || (where.Count == 1 && q.Status != 9) ? 50 : 200;
        return await db.QueryAsync(
            $"SELECT TOP({top}) P.NPR_CODE, P.NPR_DOCUMENT_NO, P.NPR_QEST_ID, D.NDM_PROPOSAL_TEXT, I.NUM_USER_NAME NUM_INITIATOR, P.NPR_INIT_DATE, " +
            "P.NPR_INITIATOR_COMMENTS, R.NUM_USER_NAME NUM_REVIEWER, P.NPR_REVIEW_DATE, P.NPR_REVIEWER_COMMENTS, ISNULL(P.NPR_TASK_STATUS,0) NPR_TASK_STATUS, " +
            "ISNULL((SELECT MAX(NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL G WHERE G.NFA_DOCUMENT_NO = D.NDM_DOCUMENT_NO),0) STATUS, D.NDM_CR_DATE, D.NDM_CR_LOGIN, ISNULL(P.NPR_KIND,0) NPR_KIND " +
            "FROM NFA_PEER_REVIEW P JOIN NFA_DOCUMENT_MASTER D ON P.NPR_DOCUMENT_NO = D.NDM_DOCUMENT_NO " +
            "LEFT JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = D.NDM_DOCUMENT_TYPE " +
            "LEFT JOIN NFA_USER_MASTER I ON I.NUM_USER_ID = P.NPR_INITIATOR_ID LEFT JOIN NFA_USER_MASTER R ON R.NUM_USER_ID = P.NPR_REVIEWER_ID " +
            $"WHERE {(q.Raised ? "P.NPR_INITIATOR_ID" : "P.NPR_REVIEWER_ID")} = @Uid " + string.Concat(where.Select(w => "AND " + w + " ")) + "ORDER BY P.NPR_INIT_DATE DESC",
            r => new PeerReviewDto(r.Long("NPR_CODE"), r.Str("NPR_DOCUMENT_NO"), r.Int("NPR_QEST_ID"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NUM_INITIATOR"),
                r.Date("NPR_INIT_DATE"), r.Text("NPR_INITIATOR_COMMENTS"), r.Str("NUM_REVIEWER"), r.Date("NPR_REVIEW_DATE"), r.Text("NPR_REVIEWER_COMMENTS"),
                r.Int("NPR_TASK_STATUS"), r.Int("STATUS"), r.Date("NDM_CR_DATE"), r.Str("NDM_CR_LOGIN"), r.Int("NPR_KIND")),
            p, ct: ct);
    }

    public async Task<CanReplyDto> CanReplyAsync(CurrentUser user, string documentNo, int questionId, CancellationToken ct)
    {
        var status = await StatusAsync(db, user, documentNo, questionId, ct);
        return status switch
        {
            null => new CanReplyDto(false, "This review is not assigned to you."),
            // A submitted review (1) may still be edited/updated by its reviewer until pre-closure.
            2 => new CanReplyDto(false, "Review pre-closure occurred !! No futher comments are allowed to submit"),
            _ => new CanReplyDto(true, string.Empty),
        };
    }

    public async Task<string> ReplyAsync(CurrentUser user, string documentNo, int questionId, string comment, CancellationToken ct)
    {
        var text = ReviewText.Require(comment, "review text");
        var (firstReply, initiatorComment) = await db.InTransactionAsync(async s =>
        {
            var check = await StatusAsync(s, user, documentNo, questionId, ct, lockRow: true);
            if (check is null) throw new NotFoundException("This review is not assigned to you.");
            if (check == 2) throw new ConflictException("Review pre-closure occurred !! No futher comments are allowed to submit");
            // check == 0 (first submission) or 1 (reviewer updating their own comment) are both allowed.
            var isFirst = check == 0;

            await s.ExecuteAsync(
                "UPDATE NFA_PEER_REVIEW SET NPR_REVIEWER_COMMENTS = @C, NPR_REVIEW_DATE = GETDATE(), NPR_TASK_STATUS = 1, NPR_ATTACHMENT_ID = 0 " +
                "WHERE NPR_DOCUMENT_NO = @Doc AND NPR_QEST_ID = @Q AND NPR_REVIEWER_ID = @Uid",
                new DbParams().Add("C", text, DbType.AnsiString, -1).Add("Doc", documentNo).Add("Q", questionId).Add("Uid", user.UserId), ct: ct);
            // Peer attachments uploaded before replying (NA_TYPE 5) are attached to the NFA.
            await s.ExecuteAsync(
                "UPDATE NFA_ATTACHEMENTS SET NA_TEMP_FLAG = 1, NA_DOCUMENT_NO = @Doc WHERE NA_DOCUMENT_NO = '0' AND NA_TYPE = @Type AND CR_LOGIN = @Login",
                new { Doc = documentNo, Type = AttachmentType.PeerAttachment, Login = user.UserName }, ct: ct);
            var isSme = Convert.ToInt32(await s.ExecuteScalarAsync("SELECT MAX(ISNULL(NPR_KIND,0)) FROM NFA_PEER_REVIEW WHERE NPR_DOCUMENT_NO = @Doc AND NPR_QEST_ID = @Q",
                new { Doc = documentNo, Q = questionId }, ct: ct) ?? 0) == 1;
            if (isFirst)
                await WorkflowAudit.LogAsync(s, documentNo, WorkflowAudit.PeerRemark,
                    $"{(isSme ? "SME" : "Peer")} review submitted by {user.UserName} (review #{questionId}).",
                    user.UserId, stage: isSme ? "SME review" : "Peer review", remarks: text, questionId: questionId, ct: ct);
            var ic = Convert.ToString(await s.ExecuteScalarAsync(
                "SELECT TOP(1) NPR_INITIATOR_COMMENTS FROM NFA_PEER_REVIEW WHERE NPR_DOCUMENT_NO = @Doc AND NPR_QEST_ID = @Q",
                new { Doc = documentNo, Q = questionId }, ct: ct)) ?? string.Empty;
            return (isFirst, ic);
        }, ct: ct);

        // Notify the initiator only on the first submission; later edits just update the comment silently.
        if (firstReply)
        {
            var ctx = await mail.BuildContextAsync(documentNo, user.UserName, ct);
            await mail.QueueAsync("NFA PEER REPLY", documentNo, ctx with { UserComments = initiatorComment, PeerComments = text }, ct);
        }
        logger.LogInformation("Peer reply {Doc}/{Q} by {User} (first={First})", documentNo, questionId, user.UserId, firstReply);
        return "Your comments have been submitted successfully.";
    }

    private static async Task<int?> StatusAsync(IDbSession s, CurrentUser user, string documentNo, int questionId, CancellationToken ct, bool lockRow = false)
    {
        var v = await s.ExecuteScalarAsync(
            $"SELECT TOP(1) ISNULL(NPR_TASK_STATUS,0) FROM NFA_PEER_REVIEW {(lockRow ? "WITH (UPDLOCK, ROWLOCK)" : string.Empty)} " +
            "WHERE NPR_DOCUMENT_NO = @Doc AND NPR_QEST_ID = @Q AND NPR_REVIEWER_ID = @Uid",
            new { Doc = documentNo, Q = questionId, Uid = user.UserId }, ct: ct);
        return v is null ? null : Convert.ToInt32(v);
    }
}
