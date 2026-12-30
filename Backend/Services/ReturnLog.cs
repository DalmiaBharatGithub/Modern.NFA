using System.Data;
using NFA.Api.Data;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>
/// Return Log (NFA_RETURN_LOG): one row per return, resubmission and reply, written in the transaction of the workflow action.
/// A cycle starts with the first return of a document in approval and ends when it is resubmitted (or answered by an approver);
/// the approver of the first return of the cycle is the initial return approver, who receives the resubmitted document.
/// </summary>
internal static class ReturnLog
{
    public const string Return = "RETURN", Resubmit = "RESUBMIT", Reply = "REPLY";

    public static async Task ReturnedAsync(IDbSession s, string doc, long by, long to, string remark, long entryId, CancellationToken ct)
    {
        var last = await LastAsync(s, doc, ct);
        // Returned again before the initial return is answered (D → C, C → A; also after the document came back to C) = same cycle.
        var sameCycle = last.Action == Return || (last.Initial is { } first && first != by && (await ReturnFlow.ChainAsync(s, doc, by, ct)).Any(c => c.ApproverId == first));
        await InsertAsync(s, doc, sameCycle ? last.Cycle : last.Cycle + 1, Return, by, to, remark, sameCycle ? last.Initial : by, null, entryId, ct);
    }

    /// <summary>Answer to a return: RESUBMIT by the creator, REPLY by an approver (re-approve).</summary>
    public static async Task AnsweredAsync(IDbSession s, string doc, string action, long by, ReturnFlow.Answer a, string remark, CancellationToken ct)
    {
        var last = await LastAsync(s, doc, ct);
        await InsertAsync(s, doc, Math.Max(last.Cycle, 1), action, by, a.Next?.ApproverId, remark, a.Chain.Count > 0 ? a.Chain[0].ApproverId : last.Initial ?? a.Next?.ApproverId,
            a.Skipped.Count > 0 ? string.Join(", ", a.Skipped) : null, null, ct);
    }

    private static async Task<(int Cycle, string Action, long? Initial)> LastAsync(IDbSession s, string doc, CancellationToken ct)
    {
        var row = await s.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) NRL_CYCLE, NRL_ACTION, ISNULL(NRL_INITIAL_APPROVER, 0) NRL_INITIAL_APPROVER FROM NFA_RETURN_LOG WITH (UPDLOCK) WHERE NRL_DOCUMENT_NO = @Doc ORDER BY NRL_ID DESC",
            r => (Cycle: r.Int("NRL_CYCLE"), Action: r.Str("NRL_ACTION"), Initial: r.Long("NRL_INITIAL_APPROVER")), new { Doc = doc }, ct: ct);
        return (row.Cycle, row.Action ?? string.Empty, row.Initial > 0 ? row.Initial : null);
    }

    private static Task InsertAsync(IDbSession s, string doc, int cycle, string action, long by, long? to, string remark, long? initial, string? skipped, long? entryId, CancellationToken ct) =>
        s.ExecuteAsync(
            "INSERT INTO NFA_RETURN_LOG (NRL_DOCUMENT_NO, NRL_CYCLE, NRL_ACTION, NRL_BY, NRL_BY_NAME, NRL_TO, NRL_TO_NAME, NRL_REMARK, " +
            "NRL_INITIAL_APPROVER, NRL_INITIAL_NAME, NRL_SKIPPED_NAMES, NRL_RETURN_ENTRY_ID, NRL_DATE) VALUES (@Doc, @Cycle, @Action, " +
            "@By, (SELECT TOP(1) LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @By), " +
            "@To, (SELECT TOP(1) LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @To), @Remark, " +
            "@Initial, (SELECT TOP(1) LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Initial), @Skipped, @Entry, GETDATE())",
            new DbParams().Add("Doc", doc).Add("Cycle", cycle).Add("Action", action).Add("By", by).Add("To", to, DbType.Int64)
                .Add("Remark", remark, DbType.AnsiString, -1).Add("Initial", initial, DbType.Int64)
                .Add("Skipped", skipped is { Length: > 1000 } ? skipped[..1000] : skipped, DbType.AnsiString, 1000).Add("Entry", entryId, DbType.Int64), ct: ct);
}
