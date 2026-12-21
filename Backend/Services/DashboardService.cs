using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>New landing dashboard – read-only aggregates over the legacy tables for the signed-in user.</summary>
public sealed class DashboardService(IDbExecutor db, NfaQueries queries) : IDashboardService
{
    public async Task<DashboardSummaryDto> SummaryAsync(CurrentUser user, CancellationToken ct)
    {
        const string sql =
            "DECLARE @FY VARCHAR(20) = (SELECT TOP(1) NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER ORDER BY NDM_CODE DESC); " +
            "WITH D AS (SELECT A.NDM_DOCUMENT_NO, A.NDM_DOC_YEAR, A.NDM_PROPOSAL_COST, " +
            " ISNULL((SELECT MAX(NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) ST, " +
            " ISNULL((SELECT MAX(NFA_CHANGE_MODE) FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) RT " +
            " FROM NFA_DOCUMENT_MASTER A WHERE A.NDM_USER_ID = @Uid) " +
            "SELECT " +
            " (SELECT COUNT(*) FROM NFA_FOR_APPROVAL WHERE NFA_ACTION_FLAG = 1 AND NFA_APPROVER_LEVEL > 0 AND NFA_APPROVER_ID = @Uid) PendingWithMe, " +
            " (SELECT COUNT(*) FROM D WHERE ST = 0 AND RT = 0) MyDrafts, " +
            " (SELECT COUNT(*) FROM D WHERE ST IN (1,2)) UnderApproval, " +
            " (SELECT COUNT(*) FROM D WHERE ST = 9 AND NDM_DOC_YEAR = @FY) ApprovedThisFy, " +
            " (SELECT COUNT(*) FROM D WHERE ST = 5) Rejected, " +
            " (SELECT COUNT(*) FROM NFA_PEER_REVIEW WHERE NPR_REVIEWER_ID = @Uid AND ISNULL(NPR_TASK_STATUS,0) = 0) OpenPeerReviews, " +
            " (SELECT ISNULL(SUM(NDM_PROPOSAL_COST),0) FROM D WHERE ST = 9 AND NDM_DOC_YEAR = @FY) ApprovedValue, " +
            " (SELECT ISNULL(AVG(CAST(DATEDIFF(day, F0.NFA_RECEIVE_DATE, F9.NFA_ACTION_DATE) AS DECIMAL(10,2))),0) " +
            "   FROM NFA_FOR_APPROVAL F9 JOIN NFA_FOR_APPROVAL F0 ON F0.NFA_DOCUMENT_NO = F9.NFA_DOCUMENT_NO AND F0.NFA_APPROVER_LEVEL = 0 " +
            "   JOIN D ON D.NDM_DOCUMENT_NO = F9.NFA_DOCUMENT_NO WHERE F9.NFA_ACTION_FLAG = 9) AvgDays";
        return await db.QueryFirstOrDefaultAsync(sql, r => new DashboardSummaryDto(
                   r.Int("PendingWithMe"), r.Int("MyDrafts"), r.Int("UnderApproval"), r.Int("ApprovedThisFy"), r.Int("Rejected"),
                   r.Int("OpenPeerReviews"), r.Dec("ApprovedValue"), Math.Round(r.Dec("AvgDays"), 1)),
                   new { Uid = user.UserId }, ct: ct)
               ?? new DashboardSummaryDto(0, 0, 0, 0, 0, 0, 0, 0);
    }

    public async Task<IReadOnlyList<PendingByTypeDto>> PendingByTypeAsync(CurrentUser user, CancellationToken ct) =>
        // Site.Master getApprover_Pending
        await db.QueryAsync(
            "SELECT DISTINCT A.NDM_DESC, ISNULL(K,0) PendingDoc FROM NFA_DOCTYP_MST A LEFT OUTER JOIN (" +
            // Only approver-level rows (NFA_APPROVER_LEVEL > 0) count as "pending approvals", matching the NFA
            // Approval list. A document returned to its creator sits on the creator's level-0 row and must NOT
            // inflate the bell/badge count (that was the "2 pending but nothing in NFA Approval" mismatch).
            "SELECT A.NDM_CODE, COUNT(DISTINCT C.NFA_DOCUMENT_NO) K FROM NFA_DOCTYP_MST A, NFA_DOCUMENT_MASTER B, NFA_FOR_APPROVAL C " +
            "WHERE A.NDM_INITIALS = B.NDM_INITIALS AND B.NDM_DOCUMENT_NO = C.NFA_DOCUMENT_NO AND C.NFA_ACTION_FLAG = 1 AND C.NFA_APPROVER_LEVEL > 0 AND C.NFA_APPROVER_ID = @Uid " +
            "GROUP BY A.NDM_CODE) B ON (A.NDM_CODE = B.NDM_CODE) WHERE A.NDM_ACTIVE = 1 ORDER BY A.NDM_DESC",
            r => new PendingByTypeDto(r.Str("NDM_DESC"), r.Int("PendingDoc")), new { Uid = user.UserId }, ct: ct);

    /// <summary>Requirement 3 — every pending action the signed-in user must take, consolidated from the
    /// approval, return and peer-review workflows. Completed/cancelled items fall out naturally because each
    /// branch only selects rows that are still waiting on this user (flag = 1, or an open peer task).</summary>
    public async Task<IReadOnlyList<PendingTaskDto>> PendingTasksAsync(CurrentUser user, CancellationToken ct)
    {
        const string sql =
            // 1) Approvals and returns waiting with this user as an approver (level > 0).
            "SELECT A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, " +
            "  CASE WHEN ISNULL(B.NFA_CHANGE_MODE,0) > 0 THEN 'Returned' ELSE 'Under Approval' END CUR_STATUS, " +
            "  CASE WHEN ISNULL(B.NFA_CHANGE_MODE,0) > 0 THEN 'Review returned document' ELSE 'Approve / Reject' END REQ_ACTION, " +
            "  B.NFA_RECEIVE_DATE RECV, DATEDIFF(DAY, ISNULL(B.NFA_RECEIVE_DATE, A.NDM_CR_DATE), GETDATE()) PDAYS, " +
            "  'APPROVAL' KIND, B.NFA_ID REFID " +
            "FROM NFA_DOCUMENT_MASTER A JOIN NFA_FOR_APPROVAL B ON A.NDM_DOCUMENT_NO = B.NFA_DOCUMENT_NO " +
            "WHERE B.NFA_APPROVER_ID = @Uid AND B.NFA_APPROVER_LEVEL > 0 AND B.NFA_ACTION_FLAG = 1 " +
            "UNION ALL " +
            // 2) Documents returned to this user as the creator (level 0) — edit and resubmit.
            "SELECT A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, 'Returned', 'Edit & resubmit', " +
            "  B.NFA_RECEIVE_DATE, DATEDIFF(DAY, ISNULL(B.NFA_RECEIVE_DATE, A.NDM_CR_DATE), GETDATE()), 'RETURN_CREATOR', B.NFA_ID " +
            "FROM NFA_DOCUMENT_MASTER A JOIN NFA_FOR_APPROVAL B ON A.NDM_DOCUMENT_NO = B.NFA_DOCUMENT_NO " +
            "WHERE B.NFA_APPROVER_ID = @Uid AND B.NFA_APPROVER_LEVEL = 0 AND B.NFA_ACTION_FLAG = 1 AND ISNULL(B.NFA_CHANGE_MODE,0) > 0 " +
            "UNION ALL " +
            // 3) Open peer / SME reviews assigned to this user (latest question set per document).
            "SELECT A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, 'Peer Review', 'Provide peer review', " +
            "  P.NPR_INIT_DATE, DATEDIFF(DAY, ISNULL(P.NPR_INIT_DATE, A.NDM_CR_DATE), GETDATE()), 'PEER', P.NPR_QEST_ID " +
            "FROM NFA_DOCUMENT_MASTER A JOIN NFA_PEER_REVIEW P ON A.NDM_DOCUMENT_NO = P.NPR_DOCUMENT_NO " +
            "WHERE P.NPR_REVIEWER_ID = @Uid AND P.NPR_TASK_STATUS IN (0,1) " +
            "  AND P.NPR_QEST_ID = (SELECT MAX(X.NPR_QEST_ID) FROM NFA_PEER_REVIEW X WHERE X.NPR_DOCUMENT_NO = P.NPR_DOCUMENT_NO AND X.NPR_REVIEWER_ID = @Uid) " +
            "ORDER BY RECV DESC";
        return await db.QueryAsync(sql, r => new PendingTaskDto(
            r.Str("NDM_DOCUMENT_NO"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("CUR_STATUS"), r.Str("REQ_ACTION"),
            r.Date("RECV"), r.Int("PDAYS"), r.Str("KIND"), r.Long("REFID")), new { Uid = user.UserId }, ct: ct);
    }

    public async Task<IReadOnlyList<NfaListItemDto>> RecentAsync(CurrentUser user, CancellationToken ct) =>
        await queries.MyDocumentsAsync(user.UserId, null, 6, ct);

    public async Task<IReadOnlyList<TrendPointDto>> TrendAsync(CurrentUser user, CancellationToken ct)
    {
        var rows = await db.QueryAsync(
            "SELECT FORMAT(M.MonthStart,'MMM') Mon, " +
            " (SELECT COUNT(*) FROM NFA_FOR_APPROVAL F, NFA_DOCUMENT_MASTER A WHERE A.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND F.NFA_APPROVER_LEVEL = 0 " +
            "   AND A.NDM_USER_ID = @Uid AND F.NFA_RECEIVE_DATE >= M.MonthStart AND F.NFA_RECEIVE_DATE < DATEADD(month,1,M.MonthStart)) Submitted, " +
            " (SELECT COUNT(*) FROM NFA_FOR_APPROVAL F, NFA_DOCUMENT_MASTER A WHERE A.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9 " +
            "   AND A.NDM_USER_ID = @Uid AND F.NFA_ACTION_DATE >= M.MonthStart AND F.NFA_ACTION_DATE < DATEADD(month,1,M.MonthStart)) Approved " +
            "FROM (SELECT DATEADD(month, -n, DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1)) MonthStart FROM (VALUES (5),(4),(3),(2),(1),(0)) V(n)) M " +
            "ORDER BY M.MonthStart",
            r => new TrendPointDto(r.Str("Mon"), r.Int("Submitted"), r.Int("Approved")), new { Uid = user.UserId }, ct: ct);
        return rows;
    }
}
