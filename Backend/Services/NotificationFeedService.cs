using System.Data.Common;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Notification bell. A document shows its LAST workflow activity, and only to the users who have to know it:
///   submitted / approved / re-submitted / reminder / approver switched → the approver (or creator) who holds the document now
///   returned  → the user it was returned to, and the approver who started the return chain
///   rejected / fully approved → the creator
/// Peer and SME reviews: the request → the chosen reviewers until they answer; the answer → the user who asked for the review.
/// The feed is derived from NFA_WORKFLOW_AUDIT, so a notification disappears as soon as the document moves on.
/// NFA_NOTIFICATION_READ records what a user has clicked.
/// </summary>
public sealed class NotificationFeedService(IDbExecutor db) : INotificationFeedService
{
    private const string WorkflowEvents = "('SUBMITTED','APPROVED','FINAL_APPROVED','REJECTED','RETURNED','RESUBMITTED','REMINDER','APPROVER_SWITCHED')";
    private static string NoNewer(string condition) =>
        $"NOT EXISTS (SELECT 1 FROM NFA_WORKFLOW_AUDIT X WHERE X.NWA_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND X.NWA_CODE > W.NWA_CODE AND {condition})";

    private static readonly string Holder = "EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND F.NFA_APPROVER_ID = @Uid AND F.NFA_ACTION_FLAG = 1)";
    private static readonly string Creator = "EXISTS (SELECT 1 FROM NFA_DOCUMENT_MASTER D WHERE D.NDM_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND D.NDM_USER_ID = @Uid)";

    private static readonly string Workflow =
        $"(W.NWA_EVENT IN {WorkflowEvents} AND {NoNewer($"X.NWA_EVENT IN {WorkflowEvents}")} AND (" +
        $" (W.NWA_EVENT IN ('REJECTED','FINAL_APPROVED') AND {Creator})" +
        $" OR (W.NWA_EVENT NOT IN ('REJECTED','FINAL_APPROVED') AND {Holder})" +
        " OR (W.NWA_EVENT = 'RETURNED' AND EXISTS (SELECT 1 FROM NFA_RETURN_LOG L WHERE L.NRL_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND L.NRL_INITIAL_APPROVER = @Uid " +
        "     AND L.NRL_ID = (SELECT MAX(M.NRL_ID) FROM NFA_RETURN_LOG M WHERE M.NRL_DOCUMENT_NO = W.NWA_DOCUMENT_NO)))))";

    private const string RequestToMe =
        "(W.NWA_EVENT = 'PEER_REMARK' AND EXISTS (SELECT 1 FROM NFA_PEER_REVIEW P WHERE P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND P.NPR_QEST_ID = W.NWA_QEST_ID " +
        " AND P.NPR_REVIEWER_ID = @Uid AND P.NPR_INITIATOR_ID = W.NWA_PERFORMED_BY AND ISNULL(P.NPR_TASK_STATUS, 0) = 0))";

    private static readonly string AnswerToMe =
        "(W.NWA_EVENT = 'PEER_REMARK' AND EXISTS (SELECT 1 FROM NFA_PEER_REVIEW P WHERE P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND P.NPR_QEST_ID = W.NWA_QEST_ID " +
        " AND P.NPR_INITIATOR_ID = @Uid AND P.NPR_REVIEWER_ID = W.NWA_PERFORMED_BY) " +
        $" AND {NoNewer($"(X.NWA_EVENT IN {WorkflowEvents} OR (X.NWA_EVENT = 'PEER_REMARK' AND X.NWA_QEST_ID = W.NWA_QEST_ID))")})";

    /// <summary>Audit rows @Uid is notified about; never the user's own actions.</summary>
    private static readonly string Relevance = $"ISNULL(W.NWA_PERFORMED_BY, -1) <> @Uid AND ({Workflow} OR {RequestToMe} OR {AnswerToMe})";

    public async Task<IReadOnlyList<NotificationDto>> FeedAsync(CurrentUser user, int take, bool unreadOnly, CancellationToken ct)
    {
        var top = take is > 0 and <= 100 ? take : 30;
        var sql =
            $"SELECT TOP({top}) W.NWA_CODE, W.NWA_DOCUMENT_NO, W.NWA_DOCUMENT_NAME, W.NWA_EVENT, W.NWA_DESCRIPTION, " +
            "W.NWA_PERFORMED_BY_NAME, CONVERT(VARCHAR, W.NWA_DATE, 120) NWA_DATE, W.NWA_NEW_STATUS, ISNULL(W.NWA_QEST_ID, 0) NWA_QEST_ID, " +
            "CASE WHEN R.NNR_USER_ID IS NULL THEN 0 ELSE 1 END IS_READ, " +
            // Where a click leads: see Target().
            $"CASE WHEN {Creator} THEN 1 ELSE 0 END IS_CREATOR, " +
            "CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND F.NFA_APPROVER_ID = @Uid AND F.NFA_APPROVER_LEVEL > 0) THEN 1 ELSE 0 END IS_APPROVER, " +
            "CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND F.NFA_APPROVER_ID = @Uid AND F.NFA_APPROVER_LEVEL = 0 AND F.NFA_ACTION_FLAG = 1) THEN 1 ELSE 0 END WITH_CREATOR, " +
            "ISNULL((SELECT MAX(ISNULL(P.NPR_KIND, 0)) FROM NFA_PEER_REVIEW P WHERE P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND P.NPR_QEST_ID = W.NWA_QEST_ID), 0) IS_SME, " +
            "CASE WHEN EXISTS (SELECT 1 FROM NFA_PEER_REVIEW P WHERE P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND P.NPR_QEST_ID = W.NWA_QEST_ID AND P.NPR_INITIATOR_ID = @Uid) THEN 1 ELSE 0 END IS_RAISED, " +
            $"{ScreenResolver.ScreenOfDocumentSql("W.NWA_DOCUMENT_NO")} SCREEN " +
            "FROM NFA_WORKFLOW_AUDIT W " +
            "LEFT JOIN NFA_NOTIFICATION_READ R ON R.NNR_AUDIT_ID = W.NWA_CODE AND R.NNR_USER_ID = @Uid " +
            $"WHERE {Relevance} " +
            (unreadOnly ? "AND R.NNR_USER_ID IS NULL " : string.Empty) +
            "ORDER BY W.NWA_CODE DESC";
        return await db.QueryAsync(sql, Map, new { Uid = user.UserId }, ct: ct);
    }

    private static NotificationDto Map(DbDataReader r)
    {
        bool creator = r.Int("IS_CREATOR") == 1, approver = r.Int("IS_APPROVER") == 1, withCreator = r.Int("WITH_CREATOR") == 1;
        var target = r.Str("NWA_EVENT") == WorkflowAudit.PeerRemark ? (r.Int("IS_SME") == 1 ? "SME" : "PEER")
            : approver && !creator ? "APPROVAL"
            : withCreator ? "EDIT"                                  // returned to the creator: open for changes and re-submission
            : "VIEW";
        return new NotificationDto(
            r.Long("NWA_CODE"), r.Str("NWA_DOCUMENT_NO"), r.Text("NWA_DOCUMENT_NAME"), r.Str("NWA_EVENT"),
            r.Text("NWA_DESCRIPTION"), r.StrOrNull("NWA_PERFORMED_BY_NAME") ?? string.Empty,
            r.Str("NWA_DATE"), r.StrOrNull("NWA_NEW_STATUS") ?? string.Empty, r.Int("IS_READ") == 1, creator, approver,
            target, ScreenResolver.ScreenKey(r.StrOrNull("SCREEN")), r.Int("NWA_QEST_ID"), r.Int("IS_RAISED") == 1);
    }

    public async Task<int> UnreadCountAsync(CurrentUser user, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(*) FROM NFA_WORKFLOW_AUDIT W " +
            "LEFT JOIN NFA_NOTIFICATION_READ R ON R.NNR_AUDIT_ID = W.NWA_CODE AND R.NNR_USER_ID = @Uid " +
            $"WHERE R.NNR_USER_ID IS NULL AND {Relevance}",
            new { Uid = user.UserId }, ct: ct));

    public async Task MarkReadAsync(CurrentUser user, MarkReadRequest req, CancellationToken ct)
    {
        if (req.All)
        {
            // Insert every currently-unread, relevant audit id for this user (idempotent via NOT EXISTS).
            await db.ExecuteAsync(
                "INSERT INTO NFA_NOTIFICATION_READ (NNR_USER_ID, NNR_AUDIT_ID, NNR_READ_DATE) " +
                "SELECT @Uid, W.NWA_CODE, GETDATE() FROM NFA_WORKFLOW_AUDIT W " +
                "WHERE NOT EXISTS (SELECT 1 FROM NFA_NOTIFICATION_READ R WHERE R.NNR_USER_ID = @Uid AND R.NNR_AUDIT_ID = W.NWA_CODE) " +
                $"AND {Relevance}",
                new { Uid = user.UserId }, ct: ct);
            return;
        }
        if (req.Ids is not { Count: > 0 }) return;
        var p = new DbParams();
        var inList = p.AddList("Id", req.Ids.Distinct());
        p.Add("Uid", user.UserId);
        await db.ExecuteAsync(
            "INSERT INTO NFA_NOTIFICATION_READ (NNR_USER_ID, NNR_AUDIT_ID, NNR_READ_DATE) " +
            "SELECT @Uid, W.NWA_CODE, GETDATE() FROM NFA_WORKFLOW_AUDIT W " +
            $"WHERE W.NWA_CODE IN ({inList}) " +
            "AND NOT EXISTS (SELECT 1 FROM NFA_NOTIFICATION_READ R WHERE R.NNR_USER_ID = @Uid AND R.NNR_AUDIT_ID = W.NWA_CODE)",
            p, ct: ct);
    }
}
