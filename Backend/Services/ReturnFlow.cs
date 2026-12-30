using System.Data;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Return chain of a document (D returned to C, C returned to the creator A) and the answer to it. The creator (reply and re-submit) and an
/// approver (re-approve) answer in the same way: the document goes to the approver who started the chain, or to a later approver of the
/// chain chosen by the user. Approvers who returned after the chosen one are bypassed; returns before the chosen one stay open.
/// </summary>
internal static class ReturnFlow
{
    // An open return: answered entries become 'INITIATOR'. NAA_ACTIVE 0 = the mail step of the return did not finish – it is open as well.
    private const string Open = "NAA_ACTIVE IN (0,1,2) AND NAA_RETURN_TO > 0 AND UPPER(ISNULL(NAA_ACTION,'')) LIKE '%RETURN%'";

    public sealed record Step(long NfaId, long ApproverId, int Level, string Name, string ReturnedTo, string Remark, string Date);

    /// <param name="Next">Approval row that receives the document; null = nobody left (the answer completes the approval).</param>
    public sealed record Answer((long NfaId, long ApproverId)? Next, string NextName, IReadOnlyList<string> Skipped, IReadOnlyList<Step> Chain)
    {
        /// <summary>" to D, who started the return. Bypassed: C." for the audit text.</summary>
        public string Describe() =>
            (Chain.Count == 0 ? string.Empty : Next!.Value.ApproverId == Chain[0].ApproverId ? $" to {NextName}, who started the return" : $" to {NextName}, chosen from the return chain") +
            "." + (Skipped.Count > 0 ? $" Bypassed: {string.Join(", ", Skipped)}." : string.Empty);
    }

    /// <summary>Approvers who are waiting for an answer, in the order they returned the document: the first one started the chain.</summary>
    public static async Task<List<Step>> ChainAsync(IDbSession s, string doc, long userId, CancellationToken ct)
    {
        var rows = await s.QueryAsync(
            "SELECT F.NFA_ID, F.NFA_APPROVER_ID, F.NFA_APPROVER_LEVEL, U.NM, T.NM TO_NM, E.NAA_INITIATOR_TEXT, CONVERT(VARCHAR, E.NAA_DATE, 120) NAA_DATE " +
            $"FROM (SELECT NAA_USER_ID, MIN(NAA_CODE) FIRST_ENTRY, MAX(NAA_CODE) LAST_ENTRY FROM NFA_ACTION_APPROVERS WHERE NAA_DOCUMENT_NO = @Doc AND {Open} GROUP BY NAA_USER_ID) NA " +
            "JOIN NFA_ACTION_APPROVERS E ON E.NAA_CODE = NA.LAST_ENTRY " +
            // Flag 0 = has returned the document and waits; an approver who has acted again since then no longer waits for an answer.
            "JOIN NFA_FOR_APPROVAL F ON F.NFA_DOCUMENT_NO = @Doc AND F.NFA_APPROVER_ID = NA.NAA_USER_ID AND F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG = 0 " +
            "OUTER APPLY (SELECT TOP(1) LTRIM(RTRIM(NUM_USER_NAME)) NM FROM NFA_USER_MASTER WHERE NUM_USER_ID = F.NFA_APPROVER_ID) U " +
            "OUTER APPLY (SELECT TOP(1) LTRIM(RTRIM(NUM_USER_NAME)) NM FROM NFA_USER_MASTER WHERE NUM_USER_ID = E.NAA_RETURN_TO) T " +
            "WHERE F.NFA_APPROVER_ID <> @Uid ORDER BY NA.FIRST_ENTRY, F.NFA_APPROVER_LEVEL",
            r => new Step(r.Long("NFA_ID"), r.Long("NFA_APPROVER_ID"), r.Int("NFA_APPROVER_LEVEL"), r.Str("NM"), r.Str("TO_NM"), Text(r.Text("NAA_INITIATOR_TEXT")), r.Str("NAA_DATE")),
            new { Doc = doc, Uid = userId }, ct: ct);
        return rows.DistinctBy(x => x.ApproverId).ToList();
    }

    /// <summary>What the reply / re-approve window shows: the question addressed to the user and the approvers the document can go to.</summary>
    public static async Task<ReturnChainDto> DescribeAsync(IDbSession s, string doc, long userId, CancellationToken ct)
    {
        var chain = await ChainAsync(s, doc, userId, ct);
        var mine = await s.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) A.NAA_INITIATOR_TEXT, LTRIM(RTRIM(U.NUM_USER_NAME)) NM FROM NFA_ACTION_APPROVERS A LEFT JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = A.NAA_USER_ID " +
            $"WHERE A.NAA_DOCUMENT_NO = @Doc AND A.NAA_RETURN_TO = @Uid AND {Open} ORDER BY A.NAA_CODE DESC",
            r => (Remark: Text(r.Text("NAA_INITIATOR_TEXT")), By: r.Str("NM")), new { Doc = doc, Uid = userId }, ct: ct);
        return new ReturnChainDto(mine.By ?? string.Empty, mine.Remark ?? string.Empty,
            chain.Select((c, i) => new ReturnStepDto(c.ApproverId, c.Name, c.Level, c.ReturnedTo, c.Remark, c.Date, i == 0)).ToList());
    }

    /// <summary>Moves the document from the user (approval row <paramref name="nfaId"/>) back up the chain. Part of the caller's transaction.</summary>
    /// <param name="target">Approver chosen by the user; null = the approver who started the chain.</param>
    public static async Task<Answer> AnswerAsync(IDbSession s, string doc, CurrentUser user, long nfaId, string reply, long? target, CancellationToken ct)
    {
        var chain = await ChainAsync(s, doc, user.UserId, ct);
        var at = target is > 0 ? chain.FindIndex(c => c.ApproverId == target) : 0;
        if (at < 0) throw new BadRequestException("Please select an approver of the return chain and try again.");

        var next = chain.Count > 0 ? (chain[at].NfaId, chain[at].ApproverId) : await NfaDocumentService.NextApproverAsync(s, doc, ct);
        var skipped = new List<string>();
        if (chain.Count > 0)
        {
            foreach (var mid in chain.Skip(at + 1))
            {
                skipped.Add(mid.Name);
                await s.ExecuteAsync(
                    "UPDATE NFA_FOR_APPROVAL SET NFA_ACTION_FLAG = 2, NFA_ACTION_DATE = GETDATE(), NFA_RECEIVE_DATE = ISNULL(NFA_RECEIVE_DATE, GETDATE()), NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id",
                    new { Doc = doc, Id = mid.NfaId }, ct: ct);
                await WorkflowAudit.LogAsync(s, doc, WorkflowAudit.Approved,
                    $"{mid.Name} (level {mid.Level}) was bypassed: the document goes back to {chain[at].Name}.",
                    user.UserId, mid.ApproverId, chain[at].ApproverId, prevStatus: "Returned", newStatus: "Under Approval", stage: $"L{mid.Level} auto-approval", ct: ct);
            }
            // The returns of the receiver and of the bypassed approvers are answered now (the one addressed to this user is closed below).
            foreach (var c in chain.Skip(at))
                await s.ExecuteAsync(
                    "UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 3, NAA_RETURN_STATUS = 'CLOSED', NAA_CLOSED_DATE = ISNULL(NAA_CLOSED_DATE, GETDATE()) " +
                    $"WHERE NAA_DOCUMENT_NO = @Doc AND NAA_USER_ID = @By AND NAA_RETURN_TO <> @Uid AND {Open}",
                    new { Doc = doc, By = c.ApproverId, Uid = user.UserId }, ct: ct);
        }

        await NfaDocumentService.ActionComment(s, "Approve", user.UserId, reply, doc, ct);
        await s.ExecuteAsync(
            "UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 2, NAA_REPLY = @Reply, NAA_ACTION = 'INITIATOR', NAA_REPLY_DATE = GETDATE(), NAA_ATTACHMENT_ID = 0, " +
            "NAA_RETURN_STATUS = 'CLOSED', NAA_CLOSED_DATE = GETDATE() WHERE NAA_ACTIVE IN (0,1) AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
            new DbParams().Add("Reply", reply, DbType.AnsiString, -1).Add("Doc", doc).Add("Uid", user.UserId), ct: ct);
        await s.ExecuteAsync(
            "UPDATE NFA_FOR_APPROVAL SET NFA_ACTION_DATE = GETDATE(), NFA_ACTION_FLAG = @Flag, NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id AND NFA_APPROVER_ID = @Uid",
            new { Flag = next is null ? DocStatus.FinalApproved : DocStatus.Approved, Doc = doc, Id = nfaId, Uid = user.UserId }, ct: ct);

        if (next is { } n)
        {
            // A receiver in the middle of the chain still owes an answer to the approver before: the document stays "Returned" for that user.
            await s.ExecuteAsync(
                "UPDATE NFA_FOR_APPROVAL SET NFA_RECEIVE_DATE = GETDATE(), NFA_ACTION_DATE = NULL, NFA_ACTION_FLAG = 1, NFA_CHANGE_MODE = @Mode WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id AND NFA_APPROVER_ID = @Aid",
                new { Mode = at > 0 ? 1 : 0, Doc = doc, Id = n.NfaId, Aid = n.ApproverId }, ct: ct);
            if (at > 0)
                await s.ExecuteAsync(
                    $"UPDATE NFA_ACTION_APPROVERS SET NAA_RETURN_STATUS = 'ACTIVE', NAA_CLOSED_DATE = NULL, NAA_CLOSE_MSG = NULL WHERE NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Aid AND {Open}",
                    new { Doc = doc, Aid = n.ApproverId }, ct: ct);
        }
        return new Answer(next, chain.Count > 0 ? chain[at].Name : string.Empty, skipped, chain);
    }

    private static string Text(string? v) => PlainText.FromHtml((v ?? string.Empty).Replace('^', '\''));
}
