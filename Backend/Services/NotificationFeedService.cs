using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Requirement 5 — the notification bell feed. Notifications are the workflow-audit rows for documents the
/// user is involved with (as creator, approver, reviewer or the from/to party of an event), excluding the
/// user's own actions. Read state is per user in NFA_NOTIFICATION_READ, so nothing is duplicated per
/// recipient and the unread counter resets correctly.
/// </summary>
public sealed class NotificationFeedService(IDbExecutor db) : INotificationFeedService
{
    // Shared predicate: an audit row is relevant to @Uid, and was not performed by @Uid.
    private const string Relevance =
        "ISNULL(W.NWA_PERFORMED_BY, -1) <> @Uid AND (" +
        "  EXISTS (SELECT 1 FROM NFA_DOCUMENT_MASTER D WHERE D.NDM_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND D.NDM_USER_ID = @Uid) " +
        "  OR EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND F.NFA_APPROVER_ID = @Uid AND F.NFA_APPROVER_LEVEL > 0) " +
        "  OR EXISTS (SELECT 1 FROM NFA_PEER_REVIEW P WHERE P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO AND P.NPR_REVIEWER_ID = @Uid) " +
        "  OR W.NWA_TO_USER = @Uid OR W.NWA_FROM_USER = @Uid)";

    public async Task<IReadOnlyList<NotificationDto>> FeedAsync(CurrentUser user, int take, bool unreadOnly, CancellationToken ct)
    {
        var top = take is > 0 and <= 100 ? take : 30;
        var sql =
            $"SELECT TOP({top}) W.NWA_CODE, W.NWA_DOCUMENT_NO, W.NWA_DOCUMENT_NAME, W.NWA_EVENT, W.NWA_DESCRIPTION, " +
            "W.NWA_PERFORMED_BY_NAME, CONVERT(VARCHAR, W.NWA_DATE, 120) NWA_DATE, W.NWA_NEW_STATUS, " +
            "CASE WHEN R.NNR_USER_ID IS NULL THEN 0 ELSE 1 END IS_READ " +
            "FROM NFA_WORKFLOW_AUDIT W " +
            "LEFT JOIN NFA_NOTIFICATION_READ R ON R.NNR_AUDIT_ID = W.NWA_CODE AND R.NNR_USER_ID = @Uid " +
            $"WHERE {Relevance} " +
            (unreadOnly ? "AND R.NNR_USER_ID IS NULL " : string.Empty) +
            "ORDER BY W.NWA_CODE DESC";
        return await db.QueryAsync(sql, r => new NotificationDto(
            r.Long("NWA_CODE"), r.Str("NWA_DOCUMENT_NO"), r.Text("NWA_DOCUMENT_NAME"), r.Str("NWA_EVENT"),
            r.Text("NWA_DESCRIPTION"), r.StrOrNull("NWA_PERFORMED_BY_NAME") ?? string.Empty,
            r.Str("NWA_DATE"), r.StrOrNull("NWA_NEW_STATUS") ?? string.Empty, r.Int("IS_READ") == 1),
            new { Uid = user.UserId }, ct: ct);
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
