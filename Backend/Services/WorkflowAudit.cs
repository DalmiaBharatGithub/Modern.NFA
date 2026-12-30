using System.Data;
using NFA.Api.Data;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>
/// Appends one immutable, plain-English row to NFA_WORKFLOW_AUDIT for a significant workflow event.
/// Participates in the caller's transaction (IDbSession) so the audit row and the workflow change
/// commit together. User and document names are resolved inside the INSERT to avoid extra round-trips.
/// </summary>
internal static class WorkflowAudit
{
    // Event codes (NWA_EVENT).
    public const string Created = "CREATED";
    public const string Submitted = "SUBMITTED";
    public const string Approved = "APPROVED";
    public const string FinalApproved = "FINAL_APPROVED";
    public const string Rejected = "REJECTED";
    public const string Returned = "RETURNED";
    public const string ReturnClosed = "RETURN_CLOSED";
    public const string ReturnCreated = "RETURN_CREATED";
    public const string Resubmitted = "RESUBMITTED";
    public const string PeerRemark = "PEER_REMARK";
    public const string Reminder = "REMINDER";
    /// <summary>Another approver at the level where the NFA is pending / at a level that is not reached yet.</summary>
    public const string ApproverSwitched = "APPROVER_SWITCHED", ApproverPlanned = "APPROVER_PLANNED";

    public static Task LogAsync(IDbSession s, string documentNo, string eventCode, string description,
        long performedBy, long? fromUser = null, long? toUser = null,
        string? prevStatus = null, string? newStatus = null, string? remarks = null,
        string? stage = null, long? returnEntryId = null, int? questionId = null, CancellationToken ct = default) =>
        s.ExecuteAsync(
            "INSERT INTO NFA_WORKFLOW_AUDIT (NWA_DOCUMENT_NO, NWA_DOCUMENT_NAME, NWA_EVENT, NWA_DESCRIPTION, " +
            "NWA_PERFORMED_BY, NWA_PERFORMED_BY_NAME, NWA_FROM_USER, NWA_FROM_NAME, NWA_TO_USER, NWA_TO_NAME, " +
            "NWA_PREV_STATUS, NWA_NEW_STATUS, NWA_REMARKS, NWA_STAGE, NWA_RETURN_ENTRY_ID, NWA_QEST_ID, NWA_DATE) " +
            "VALUES (@Doc, " +
            "(SELECT TOP(1) NDM_PROPOSAL_TEXT FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc), " +
            "@Event, @Desc, @By, " +
            "(SELECT LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @By), " +
            "@From, CASE WHEN @From IS NULL THEN NULL ELSE (SELECT LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @From) END, " +
            "@To,   CASE WHEN @To   IS NULL THEN NULL ELSE (SELECT LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @To)   END, " +
            "@Prev, @New, @Remarks, @Stage, @RetId, @Qest, GETDATE())",
            new DbParams()
                .Add("Doc", documentNo)
                .Add("Event", eventCode)
                .Add("Desc", description, DbType.AnsiString, 1000)
                .Add("By", performedBy)
                .Add("From", fromUser)
                .Add("To", toUser)
                .Add("Prev", prevStatus)
                .Add("New", newStatus)
                .Add("Remarks", remarks, DbType.AnsiString, -1)
                .Add("Stage", stage)
                .Add("RetId", returnEntryId)
                .Add("Qest", questionId, DbType.Int32),
            ct: ct);
}
