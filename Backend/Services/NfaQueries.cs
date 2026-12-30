using System.Data.Common;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>Read queries shared by several services (legacy getDocument_Menudata, getSavedNFA, document status).</summary>
public sealed class NfaQueries(IDbExecutor db)
{
    public async Task<IReadOnlyList<NfaListItemDto>> MyDocumentsAsync(long userId, int? nfaType, int? top, CancellationToken ct, string? scope = null, DbParams? scopeParams = null, bool? custom = null)
    {
        // custom: true = Custom NFA documents only (CAPEX and OPEX), false = without them, null = no difference (dashboard, commercial).
        var type = custom == true ? "AND ISNULL(B.NDT_CUSTOM_NFA,0) > 0 AND B.FK_NDM_CODE IN (1,2) "
            : "AND (@T IS NULL OR B.FK_NDM_CODE = @T) " + (custom == false ? "AND ISNULL(B.NDT_CUSTOM_NFA,0) <= 0 " : string.Empty);
        var sql =
            $"SELECT {(top is > 0 ? $"TOP({top.Value})" : string.Empty)} A.NDM_CODE, A.NDM_DOCUMENT_NO, A.NDM_DOCUMENT_TYPE, B.NDT_DESC, A.NDM_PROPOSAL_TEXT, " +
            "A.NDM_PROPOSAL_COST, A.NDM_CR_DATE, A.NDM_DOC_YEAR, A.NDM_CR_LOGIN, " +
            "ISNULL((SELECT MAX(C.NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) STATUS, " +
            // Document-level: a document is 'Returned' whenever ANY level is awaiting a return (change mode > 0),
            // not only when it was returned to the viewer. Matches the logic used by the document-status screen.
            "ISNULL((SELECT MAX(NFA_CHANGE_MODE) FROM NFA_FOR_APPROVAL C WHERE NFA_CHANGE_MODE > 0 AND C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) RETURN_STATUS, " +
            "D.NDS_DESCRIPTION, (SELECT TOP(1) NAA_INITIATOR_TEXT FROM NFA_ACTION_APPROVERS E WHERE E.NAA_ACTIVE = 1 AND E.NAA_DOCUMENT_NO = A.NDM_DOCUMENT_NO ORDER BY E.NAA_CODE DESC) NAA_INITIATOR_TEXT " +
            "FROM NFA_DOCUMENT_TYPE B, NFA_DOCUMENT_STATUS D, NFA_DOCUMENT_MASTER A " +
            "WHERE A.NDM_DOCUMENT_TYPE = B.NDT_CODE AND D.NDS_CODE = ISNULL((SELECT MAX(C.NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) " +
            $"AND A.NDM_USER_ID = @Uid {type}" + (scope is null ? string.Empty : $"AND {scope} ") + "ORDER BY A.NDM_CODE DESC";
        return await db.QueryAsync(sql, MapListItem, (scopeParams ?? new DbParams()).Add("Uid", userId).Add("T", nfaType), ct: ct);
    }

    public static NfaListItemDto MapListItem(DbDataReader r) => new(
        r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_CODE"), r.Int("NDM_DOCUMENT_TYPE"), r.Str("NDT_DESC"), r.Int("STATUS"), r.Int("RETURN_STATUS"),
        r.Dec("NDM_PROPOSAL_COST"), r.Text("NDM_PROPOSAL_TEXT"), r.Date("NDM_CR_DATE"), r.Str("NDS_DESCRIPTION"), r.Text("NAA_INITIATOR_TEXT"),
        r.Str("NDM_DOC_YEAR"), r.Str("NDM_CR_LOGIN"));

    public sealed record Master(
        string DocumentNo, long UserId, int Business, int Ou, int Prg, int Budget, int DocType, string DocTypeName, decimal Cost,
        string ProposalText, string LinkedProposal, string CreatedBy, DateTime? CreatedOn, int Status, int ReturnFlag,
        string InitiatorText, string FinalDeleteDate, string Initials, string FinancialYear);

    /// <summary>getSavedNFA(…, 1) – null when the document does not exist.</summary>
    public Task<Master?> MasterAsync(IDbSession s, string documentNo, CancellationToken ct) =>
        s.QueryFirstOrDefaultAsync(
            "SELECT A.NDM_DOCUMENT_NO, A.NDM_USER_ID, A.NDM_BUSINESS, A.NDM_OU, A.NDM_PR_GROUP, A.NDM_BUDGET, A.NDM_DOCUMENT_TYPE, T.NDT_DESC, " +
            "A.NDM_PROPOSAL_COST, A.NDM_PROPOSAL_TEXT, A.NDM_REF_PRPOPOSAL, A.NDM_CR_LOGIN, A.NDM_CR_DATE, A.NDM_INITIALS, A.NDM_DOC_YEAR, " +
            "ISNULL((SELECT MAX(NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL C WHERE C.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) DOC_STATUS, " +
            "ISNULL((SELECT MAX(NFA_CHANGE_MODE) FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),0) RETURN_FLAG, " +
            "(SELECT TOP(1) NAA_INITIATOR_TEXT FROM NFA_ACTION_APPROVERS E WHERE E.NAA_ACTIVE = 1 AND E.NAA_DOCUMENT_NO = A.NDM_DOCUMENT_NO ORDER BY E.NAA_CODE DESC) NAA_INITIATOR_TEXT, " +
            "ISNULL((SELECT TOP(1) REPLACE(CONVERT(VARCHAR(10),DATEADD(YEAR,1,NFA_ACTION_DATE),102),'.','-') FROM NFA_FOR_APPROVAL WHERE NFA_ACTION_FLAG = 9 AND NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO),'') FINAL_DEL_DATE " +
            "FROM NFA_DOCUMENT_MASTER A LEFT JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = A.NDM_DOCUMENT_TYPE WHERE A.NDM_DOCUMENT_NO = @Doc",
            r => new Master(r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_USER_ID"), r.Int("NDM_BUSINESS"), r.Int("NDM_OU"), r.Int("NDM_PR_GROUP"),
                r.Int("NDM_BUDGET"), r.Int("NDM_DOCUMENT_TYPE"), r.Str("NDT_DESC"), r.Dec("NDM_PROPOSAL_COST"), r.Text("NDM_PROPOSAL_TEXT"),
                r.Str("NDM_REF_PRPOPOSAL"), r.Str("NDM_CR_LOGIN"), r.Date("NDM_CR_DATE"), r.Int("DOC_STATUS"), r.Int("RETURN_FLAG"),
                r.Text("NAA_INITIATOR_TEXT"), r.Str("FINAL_DEL_DATE"), r.Str("NDM_INITIALS"), r.Str("NDM_DOC_YEAR")),
            new { Doc = documentNo }, ct: ct);

    public Task<Master?> MasterAsync(string documentNo, CancellationToken ct) => MasterAsync(db, documentNo, ct);

    public async Task<List<(string Field, string Value)>> FieldsAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync("SELECT NDT_FIELD, NDT_FIELD_VALUE FROM NFA_DOCUMENT_TRN WHERE NDT_DOCUMENT_NUMBER = @Doc ORDER BY NDT_CODE",
            r => (r.Str("NDT_FIELD"), r.Str("NDT_FIELD_VALUE").Replace('^', '\'')), new { Doc = documentNo }, ct: ct);
}
