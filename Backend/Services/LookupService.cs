using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Drop-down data (mstrSQL getDocumentType, getOU, getPRGroup, getFY, getNFAType, getDocStatus_New, getUserList …).</summary>
public sealed class LookupService(IDbExecutor db, ScreenResolver screens) : ILookupService
{
    private static OptionDto Opt(System.Data.Common.DbDataReader r) => new(r.Long("CODE"), r.Str("DESC"));

    public async Task<IReadOnlyList<OptionDto>> DocumentTypesAsync(string? screen, int? groupCode, int? nfaType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(screen) && groupCode is null)
        {
            // Filter list (getDocumentType_for_Filter) – optionally limited to an NFA type.
            return await db.QueryAsync(
                "SELECT DISTINCT NDT_CODE CODE, NDT_DESC [DESC] FROM NFA_DOCUMENT_TYPE WHERE NDT_ACTIVE > 0 AND (@T IS NULL OR FK_NDM_CODE = @T) ORDER BY [DESC]",
                Opt, new DbParams().Add("T", nfaType), ct: ct);
        }

        int g, t;
        if (!string.IsNullOrWhiteSpace(screen)) { var s = await screens.ResolveAsync(screen, nfaType, ct); g = s.GroupCode; t = s.NfaType; }
        else { g = groupCode!.Value; t = nfaType ?? 0; }

        // NDT_CUSTOM_NFA flags a Custom NFA document type (1 = custom, 0 = standard).
        return await db.QueryAsync(
            "SELECT DISTINCT A.NDT_CODE CODE, A.NDT_DESC [DESC], ISNULL(A.NDT_CUSTOM_NFA,0) NDT_CUSTOM_NFA " +
            "FROM NFA_DOCUMENT_TYPE A, NFA_DOCTYP_MST B, NFA_DOCUMENT_SCREEN C " +
            "WHERE A.FK_NDM_CODE = B.NDM_CODE AND B.NDM_CODE = C.FK_NDM_CODE AND A.NDT_ACTIVE > 0 AND B.NDM_ACTIVE > 0 " +
            "AND C.FK_NMG_CODE = @G AND C.FK_NDM_CODE = @T ORDER BY [DESC]",
            r => new OptionDto(r.Long("CODE"), r.Str("DESC"), r.Int("NDT_CUSTOM_NFA") > 0), new { G = g, T = t }, ct: ct);
    }

    public IReadOnlyList<OptionDto> BudgetPlans() => [new(1, "Budgeted"), new(2, "Non-Budgeted")];

    public Task<IReadOnlyList<OptionDto>> BudgetTypesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<OptionDto>>([new(1, "BUDGETED"), new(2, "NON-BUDGETED"), new(3, "NOT APPLIED")]);

    public async Task<IReadOnlyList<OptionDto>> OperatingUnitsAsync(int? businessId, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT NOU_CODE CODE, NOU_OU_DESC [DESC] FROM NFA_OPERATING_UNITS WHERE NOU_ACTIVE > 0 AND (@B IS NULL OR TRY_CONVERT(bigint, NOU_BUSINESS) = @B) ORDER BY NOU_CODE",
            Opt, new DbParams().Add("B", businessId), ct: ct);

    public async Task<IReadOnlyList<OptionDto>> OperatingUnitsByRuleAsync(int docType, int budget, int department, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT NOU_CODE CODE, NOU_OU_DESC [DESC] FROM NFA_OPERATING_UNITS WHERE NOU_ACTIVE > 0 AND NOU_CODE IN (" +
            "SELECT DISTINCT NR_OU FROM NFA_ROUTING WHERE NR_DOC_TYPE = @D AND NR_BUDGET_FLAG = @B AND NR_PRG = @P) ORDER BY NOU_CODE",
            Opt, new { D = docType, B = budget, P = department }, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> DepartmentsAsync(CancellationToken ct) =>
        await db.QueryAsync(
                        // NPG_GROUP_NAME vs NF_CODE and NPG_CODE may be varchar or numeric in legacy data; match numeric-or-text and
                        // guard NPG_CODE > 0 with TRY_CONVERT so a non-numeric value can't throw "varchar to numeric".
            "SELECT DISTINCT A.NPG_CODE CODE, B.NF_DESC + ' [' + A.NPG_DESC + ']' [DESC] FROM NFA_PR_GROUP A, NFA_FUNCTIONS B " +
            "WHERE (TRY_CONVERT(bigint, A.NPG_GROUP_NAME) = TRY_CONVERT(bigint, B.NF_CODE) OR CAST(A.NPG_GROUP_NAME AS NVARCHAR(50)) = CAST(B.NF_CODE AS NVARCHAR(50))) " +
            "AND TRY_CONVERT(bigint, A.NPG_CODE) > 0 AND A.NPG_ACTIVE > 0 ORDER BY [DESC]", Opt, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> FinancialYearsAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT DISTINCT NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER WHERE NDM_DOC_YEAR IS NOT NULL ORDER BY NDM_DOC_YEAR DESC",
            r => new OptionDto(r.Str("NDM_DOC_YEAR"), r.Str("NDM_DOC_YEAR")), ct: ct);

    public async Task<IReadOnlyList<OptionDto>> NfaTypesAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT NDM_CODE CODE, NDM_DESC [DESC] FROM NFA_DOCTYP_MST WHERE NDM_ACTIVE = 1 ORDER BY NDM_CODE", Opt, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> StatusesAsync(CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT * FROM (SELECT NDS_CODE CODE, NDS_DESCRIPTION [DESC] FROM NFA_DOCUMENT_STATUS WHERE NDS_CODE IN (2,5,9) " +
            "UNION ALL SELECT 7 CODE, 'RETURNED' [DESC]) A ORDER BY CODE", Opt, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> UsersAsync(string? search, string? kind, CancellationToken ct)
    {
        // kind: CRT creators (default) | APV approvers | CBI collaboration initiators | CBR collaboration reviewers (getUserList)
        var k = (kind ?? "CRT").ToUpperInvariant();
        var source = k switch
        {
            "APV" => "SELECT DISTINCT A.NUM_USER_ID, A.NUM_USER_NAME, A.NUM_USER_CODE FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_APPROVER_LEVEL > 0",
            "CBI" => "SELECT DISTINCT A.NUM_USER_ID, A.NUM_USER_NAME, A.NUM_USER_CODE FROM NFA_USER_MASTER A, NFA_PEER_REVIEW B WHERE A.NUM_USER_ID = B.NPR_INITIATOR_ID",
            "CBR" => "SELECT DISTINCT A.NUM_USER_ID, A.NUM_USER_NAME, A.NUM_USER_CODE FROM NFA_USER_MASTER A, NFA_PEER_REVIEW B WHERE A.NUM_USER_ID = B.NPR_REVIEWER_ID",
            _ => "SELECT DISTINCT A.NUM_USER_ID, A.NUM_USER_NAME, A.NUM_USER_CODE FROM NFA_USER_MASTER A WHERE A.NUM_USER_ACTIVE = 1",
        };
        var term = string.IsNullOrWhiteSpace(search) ? null : "%" + EscapeLike(search.Trim()) + "%";
        return await db.QueryAsync(
            $"SELECT TOP(200) * FROM ({source}) U WHERE (@Q IS NULL OR U.NUM_USER_NAME LIKE @Q ESCAPE '\\' OR CAST(U.NUM_USER_CODE AS VARCHAR(20)) LIKE @Q ESCAPE '\\') ORDER BY U.NUM_USER_NAME",
            r => new OptionDto(r.Long("NUM_USER_ID"), $"{r.Str("NUM_USER_NAME")} ({r.Str("NUM_USER_CODE")})"), new DbParams().Add("Q", term), ct: ct);
    }

    public async Task<IReadOnlyList<OptionDto>> BusinessesAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT NB_CODE CODE, NB_DESC [DESC] FROM NFA_BUSINESS WHERE ISNULL(NB_ACTIVE, 1) > 0 ORDER BY NB_CODE", Opt, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> UserTypesAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT NUT_CODE CODE, NUT_DESC [DESC] FROM NFA_USER_TYPE ORDER BY NUT_CODE", Opt, ct: ct);

    public async Task<IReadOnlyList<OptionDto>> DesignationsAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT ND_CODE CODE, ND_DESC [DESC] FROM NFA_DESIGNATION WHERE ISNULL(ND_ACTIVE, 1) > 0 ORDER BY ND_CODE", Opt, ct: ct);

    public static string EscapeLike(string v) => v.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    /// <summary>Approved NFAs (final flag 9) for an operating unit, in the current and previous financial year,
    /// offered as linked/reference proposals. The "current + previous FY" window is the two most recent distinct
    /// NDM_DOC_YEAR values in the system (NDM_DOC_YEAR is a text FY code, so this avoids year arithmetic).</summary>
    public async Task<IReadOnlyList<LinkedProposalDto>> ApprovedProposalsAsync(int ou, CancellationToken ct) =>
        await db.QueryAsync(
            "WITH FYs AS (SELECT DISTINCT TOP(2) NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER WHERE NDM_DOC_YEAR IS NOT NULL ORDER BY NDM_DOC_YEAR DESC) " +
            "SELECT TOP(300) A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR " +
            "FROM NFA_DOCUMENT_MASTER A " +
            "WHERE A.NDM_OU = @Ou AND A.NDM_DOC_YEAR IN (SELECT NDM_DOC_YEAR FROM FYs) " +
            "AND EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9) " +
            "ORDER BY A.NDM_DOC_YEAR DESC, A.NDM_DOCUMENT_NO DESC",
            r => new LinkedProposalDto(r.Str("NDM_DOCUMENT_NO"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR")),
            new { Ou = ou }, ct: ct);
}
