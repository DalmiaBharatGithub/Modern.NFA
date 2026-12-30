using System.Data;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Changes the approver of a submitted NFA at a level that is pending with him or that the NFA has not reached yet (Release Strategy → Switch Approver).
/// Levels that were decided, or whose approver has returned the NFA and waits for the answer, are not changed. Every change is in the activity log.
/// </summary>
internal static class NfaApproverSwitch
{
    public const string Pending = "PENDING", NotReached = "NOT_REACHED", Decided = "APPROVED", Returned = "RETURNED", Closed = "CLOSED";

    // The approver has returned the NFA: flag 0 as well, but he is waiting for an answer.
    private const string HasReturned = "EXISTS (SELECT 1 FROM NFA_ACTION_APPROVERS R WHERE R.NAA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND R.NAA_USER_ID = F.NFA_APPROVER_ID " +
        "AND R.NAA_ACTIVE IN (0,1,2) AND R.NAA_RETURN_TO > 0 AND UPPER(ISNULL(R.NAA_ACTION,'')) LIKE '%RETURN%')";

    /// <summary>Condition on NFA_FOR_APPROVAL F: the NFA is in approval, and the level is pending or not reached.</summary>
    public const string Changeable = "F.NFA_APPROVER_LEVEL > 0 AND (F.NFA_ACTION_FLAG = 1 OR (ISNULL(F.NFA_ACTION_FLAG, 0) = 0 AND NOT " + HasReturned + ")) " +
        "AND EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL O WHERE O.NFA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND O.NFA_ACTION_FLAG = 1) " +
        "AND NOT EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND C.NFA_ACTION_FLAG IN (5, 9))";

    public static async Task<IReadOnlyList<NfaApproverRowDto>> RowsAsync(IDbSession s, string doc, CancellationToken ct) =>
        await s.QueryAsync(
            "SELECT F.NFA_ID, F.NFA_APPROVER_LEVEL, F.NFA_APPROVER_ID, LTRIM(RTRIM(ISNULL(U.NUM_USER_NAME, ''))) NM, ISNULL(U.NUM_USER_MAIL, '') MAIL, ISNULL(U.NUM_USER_ACTIVE, 2) ACT, " +
            $"CASE WHEN F.NFA_ACTION_FLAG IN (2, 9) THEN 'APPROVED' WHEN F.NFA_ACTION_FLAG = 5 THEN 'CLOSED' WHEN F.NFA_ACTION_FLAG = 1 THEN 'PENDING' WHEN {HasReturned} THEN 'RETURNED' ELSE 'NOT_REACHED' END ST, " +
            $"CASE WHEN {Changeable} THEN 1 ELSE 0 END CAN_CHANGE FROM NFA_FOR_APPROVAL F LEFT JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = F.NFA_APPROVER_ID " +
            "WHERE F.NFA_DOCUMENT_NO = @Doc AND F.NFA_APPROVER_LEVEL > 0 ORDER BY F.NFA_APPROVER_LEVEL, F.NFA_ID",
            r => new NfaApproverRowDto(r.Long("NFA_ID"), r.Int("NFA_APPROVER_LEVEL"), r.Long("NFA_APPROVER_ID"), r.Str("NM"), r.Str("MAIL"), r.Int("ACT") == 1, r.Str("ST"), r.Int("CAN_CHANGE") == 1),
            new { Doc = doc }, ct: ct);

    /// <summary>Moves one level to the new approver. Part of the caller's transaction. Returns true when the NFA is pending at this level now.</summary>
    public static async Task<bool> ApplyAsync(IDbSession s, CurrentUser by, string doc, long nfaId, long oldId, long newId, string reason, CancellationToken ct)
    {
        var row = await s.QueryFirstOrDefaultAsync(
            $"SELECT F.NFA_APPROVER_LEVEL, ISNULL(F.NFA_ACTION_FLAG, 0) FLAG FROM NFA_FOR_APPROVAL F WITH (UPDLOCK) WHERE F.NFA_ID = @Id AND F.NFA_DOCUMENT_NO = @Doc AND F.NFA_APPROVER_ID = @Old AND {Changeable}",
            r => (Level: r.Int("NFA_APPROVER_LEVEL"), Flag: r.Int("FLAG")), new { Id = nfaId, Doc = doc, Old = oldId }, ct: ct);
        if (row.Level <= 0) throw new ConflictException($"NFA# {doc} has changed in the meantime, or this level was decided already. Please search again and try again.");

        var other = await s.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) NFA_APPROVER_LEVEL + 1 LVL FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @New AND NFA_ID <> @Id ORDER BY NFA_APPROVER_LEVEL",
            r => r.Int("LVL"), new { Doc = doc, New = newId, Id = nfaId }, ct: ct);
        if (other == 1) throw new BusinessRuleException($"The new approver has created NFA# {doc} and cannot approve it at level {row.Level}.");
        if (other > 1) throw new BusinessRuleException($"The new approver is already the approver of level {other - 1} in NFA# {doc}.");

        var pending = row.Flag == 1;
        await s.ExecuteAsync(
            // A pending NFA is with the new approver from today.
            $"UPDATE NFA_FOR_APPROVAL SET NFA_APPROVER_ID = @New{(pending ? ", NFA_RECEIVE_DATE = GETDATE()" : string.Empty)} WHERE NFA_ID = @Id AND NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @Old",
            new { New = newId, Id = nfaId, Doc = doc, Old = oldId }, ct: ct);
        // Returned to the old approver: the new one answers the return.
        if (pending)
            await s.ExecuteAsync(
                "UPDATE NFA_ACTION_APPROVERS SET NAA_RETURN_TO = @New WHERE NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Old AND NAA_ACTIVE IN (0,1,2) AND UPPER(ISNULL(NAA_ACTION,'')) LIKE '%RETURN%'",
                new { New = newId, Doc = doc, Old = oldId }, ct: ct);

        var names = await s.QueryAsync("SELECT NUM_USER_ID, LTRIM(RTRIM(NUM_USER_NAME)) NM FROM NFA_USER_MASTER WHERE NUM_USER_ID IN (@Old, @New)",
            r => (Id: r.Long("NUM_USER_ID"), Name: r.Str("NM")), new { Old = oldId, New = newId }, ct: ct);
        string Name(long id) => names.FirstOrDefault(n => n.Id == id).Name is { Length: > 0 } n ? n : $"user {id}";
        await WorkflowAudit.LogAsync(s, doc, pending ? WorkflowAudit.ApproverSwitched : WorkflowAudit.ApproverPlanned,
            $"Approver of level {row.Level} changed from {Name(oldId)} to {Name(newId)} by {by.UserName}" + (pending ? "; the NFA is pending with the new approver." : "; the NFA has not reached this level yet."),
            by.UserId, oldId, newId, prevStatus: "Under Approval", newStatus: "Under Approval", remarks: reason, stage: $"L{row.Level}", ct: ct);
        return pending;
    }
}
