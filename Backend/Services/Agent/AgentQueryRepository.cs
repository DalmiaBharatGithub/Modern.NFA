using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Agent;

/// <summary>
/// SQL for NAFA. Every filter value is a parameter; the visibility rule of NFA Logs is always applied.
/// Status: 0 draft, 1 under approval (flags 1/2), 5 rejected, 7 returned (change mode &gt; 0), 9 approved.
/// </summary>
public sealed class AgentQueryRepository(IDbExecutor db, INfaLogService logs, IOptions<ApplicationOptions> app)
{
    private const string Base =
        "SELECT A.NDM_DOCUMENT_NO, A.NDM_DOC_NUMBER, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR, A.NDM_CR_DATE, A.NDM_CR_LOGIN, A.NDM_PROPOSAL_COST, " +
        "A.NDM_OU, A.NDM_BUDGET, A.NDM_BUSINESS, ISNULL(B.NOU_OU_DESC,'') OU_NAME, ISNULL(C.NPG_DESC2, ISNULL(C.NPG_DESC,'')) DEPT_NAME, " +
        "ISNULL(D.NDM_DESC,'') NFA_TYPE, ISNULL(E.NDT_DESC,'') DOC_TYPE, " +
        "CASE WHEN ISNULL(S.CHG,0) > 0 AND ISNULL(S.FLAG,0) NOT IN (5,9) THEN 7 WHEN ISNULL(S.FLAG,0) IN (1,2) THEN 1 ELSE ISNULL(S.FLAG,0) END ST, " +
        "(SELECT TOP(1) UPPER(U.NUM_USER_NAME) FROM NFA_FOR_APPROVAL P JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = P.NFA_APPROVER_ID " +
        "  WHERE P.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND P.NFA_ACTION_FLAG = 1 ORDER BY P.NFA_ID) PENDING_WITH " +
        "FROM NFA_DOCUMENT_MASTER A " +
        "JOIN NFA_DOCUMENT_TYPE E ON A.NDM_DOCUMENT_TYPE = E.NDT_CODE " +
        "LEFT JOIN NFA_DOCTYP_MST D ON E.FK_NDM_CODE = D.NDM_CODE " +
        "LEFT JOIN NFA_OPERATING_UNITS B ON A.NDM_OU = B.NOU_CODE " +
        "LEFT JOIN NFA_PR_GROUP C ON A.NDM_PR_GROUP = C.NPG_CODE " +
        "OUTER APPLY (SELECT MAX(ISNULL(F.NFA_ACTION_FLAG,0)) FLAG, MAX(ISNULL(F.NFA_CHANGE_MODE,0)) CHG FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO) S ";

    public static string StatusText(int s) => s switch
    {
        0 => "Draft", 1 => "Under approval", 5 => "Rejected", 7 => "Returned", 9 => "Approved", _ => "Unknown",
    };

    private async Task<(string Where, DbParams P)> BuildAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fyValues, CancellationToken ct)
    {
        var p = new DbParams();
        var w = new List<string>();
        var ctx = await logs.UserContextAsync(user, ct);
        if (NfaLogService.VisibilityClause(user, ctx, app.Value.AdminUserType, p) is { } visible) w.Add(visible);

        if (f.DocNumbers.Count > 0) w.Add($"A.NDM_DOC_NUMBER IN ({p.AddList("Dn", f.DocNumbers.Take(20))})");
        if (f.FyStartYears.Count > 0)
        {
            var values = f.FyStartYears.SelectMany(y => fyValues.TryGetValue(y, out var v) ? v : []).Distinct().ToList();
            w.Add(values.Count == 0 ? "1 = 0" : $"A.NDM_DOC_YEAR IN ({p.AddList("Fy", values)})");
        }
        if (f.PlantIds.Count > 0)
        {
            var ids = p.AddList("Pl", f.PlantIds.Take(50));
            var texts = p.AddList("Pt", f.PlantIds.Take(50).Select(i => i.ToString(CultureInfo.InvariantCulture)));
            // Plant = creator's OU, or one of the OUs selected on a commercial NFA (NFA_DOCUMENT_TRN.selectedOU, comma list).
            w.Add($"(A.NDM_OU IN ({ids}) OR EXISTS (SELECT 1 FROM NFA_DOCUMENT_TRN T CROSS APPLY dbo.splitString(T.NDT_FIELD_VALUE, ',') X " +
                  $"WHERE T.NDT_DOCUMENT_NUMBER = A.NDM_DOCUMENT_NO AND T.NDT_FIELD = 'selectedOU' AND LTRIM(RTRIM(X.Data)) IN ({texts})))");
        }
        if (Date(f.FromDate) is { } from) { w.Add("A.NDM_CR_DATE >= @From"); p.Add("From", from); }
        if (Date(f.ToDate) is { } to) { w.Add("A.NDM_CR_DATE < @To"); p.Add("To", to.AddDays(1)); }
        if (f.CreatedByIds.Count > 0) w.Add($"A.NDM_USER_ID IN ({p.AddList("Cb", f.CreatedByIds.Take(50))})");
        if (f.ApprovedByIds.Count > 0)
            w.Add($"EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL Q WHERE Q.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND Q.NFA_APPROVER_LEVEL > 0 AND Q.NFA_ACTION_FLAG IN (2,9) AND Q.NFA_APPROVER_ID IN ({p.AddList("Ab", f.ApprovedByIds.Take(50))}))");
        if (f.PendingWithIds.Count > 0)
            w.Add($"EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL Q WHERE Q.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND Q.NFA_APPROVER_LEVEL > 0 AND Q.NFA_ACTION_FLAG = 1 AND Q.NFA_APPROVER_ID IN ({p.AddList("Pw", f.PendingWithIds.Take(50))}))");
        if (!string.IsNullOrWhiteSpace(f.Keyword)) { w.Add("A.NDM_PROPOSAL_TEXT LIKE @Kw ESCAPE '\\'"); p.Add("Kw", "%" + LookupService.EscapeLike(f.Keyword.Trim()) + "%"); }

        var where = w.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", w) + " ";
        return (where, p);
    }

    private static string StatusWhere(AgentFilterDto f, DbParams p) =>
        f.Statuses.Count == 0 ? string.Empty : $"WHERE Z.ST IN ({p.AddList("St", f.Statuses.Distinct())}) ";

    public async Task<(int Total, List<AgentBreakdownDto> ByStatus, List<AgentBreakdownDto> ByPlant)> CountAsync(
        CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        var byStatus = await db.QueryAsync($"SELECT ST, COUNT(*) N FROM ({inner}) Y GROUP BY ST ORDER BY N DESC",
            r => (St: r.Int("ST"), N: r.Int("N")), p, ct: ct);
        var byPlant = await db.QueryAsync($"SELECT TOP(10) OU_NAME, COUNT(*) N FROM ({inner}) Y GROUP BY OU_NAME ORDER BY N DESC",
            r => new AgentBreakdownDto(r.Str("OU_NAME").Length == 0 ? "(not set)" : r.Str("OU_NAME"), r.Int("N")), p, ct: ct);
        return (byStatus.Sum(x => x.N), byStatus.Select(x => new AgentBreakdownDto(StatusText(x.St), x.N)).ToList(), byPlant);
    }

    public async Task<(int Total, List<AgentRowDto> Rows)> ListAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, int top, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        var total = Convert.ToInt32(await db.ExecuteScalarAsync($"SELECT COUNT(*) FROM ({inner}) Y", p, ct: ct) ?? 0);
        var rows = await db.QueryAsync($"SELECT TOP({top}) * FROM ({inner}) Y ORDER BY Y.NDM_CR_DATE DESC, Y.NDM_DOCUMENT_NO", MapRow, p, ct: ct);
        return (total, rows);
    }

    public async Task<List<object?[]>> ExportRowsAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, int top, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        return await db.QueryAsync(
            $"SELECT TOP({top}) Y.*, ISNULL(BU.NB_DESC,'') BUSINESS, " +
            "(SELECT MAX(F.NFA_ACTION_DATE) FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = Y.NDM_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9) APPROVED_ON, " +
            "(SELECT COUNT(1) FROM NFA_ATTACHEMENTS AT WHERE AT.NA_DOCUMENT_NO = Y.NDM_DOCUMENT_NO) ATTACHMENTS " +
            $"FROM ({inner}) Y LEFT JOIN NFA_BUSINESS BU ON BU.NB_CODE = Y.NDM_BUSINESS ORDER BY Y.NDM_CR_DATE DESC, Y.NDM_DOCUMENT_NO",
            r => new object?[]
            {
                r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_DOC_NUMBER"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), r.Date("NDM_CR_DATE"),
                r.Str("NDM_CR_LOGIN"), r.Str("BUSINESS"), r.Str("OU_NAME"), r.Str("DEPT_NAME"), r.Str("NFA_TYPE"), r.Str("DOC_TYPE"),
                r.Int("NDM_BUDGET") == 1 ? "Budgeted" : r.Int("NDM_BUDGET") == 2 ? "Unbudgeted" : string.Empty,
                r.Dec("NDM_PROPOSAL_COST"), StatusText(r.Int("ST")), r.Str("PENDING_WITH"), r.Date("APPROVED_ON"), r.Int("ATTACHMENTS"),
            }, p, ct: ct);
    }

    public static readonly string[] ExportHeaders =
        ["NFA Number", "Running No.", "Proposal / Subject", "Financial Year", "Created On", "Created By", "Business", "Plant / OU",
         "Department", "NFA Type", "Document Type", "Budget", "Cost (Lacs)", "Status", "Pending With", "Final Approved On", "Attachments"];
    public static readonly double[] ExportWidths = [30, 11, 60, 13, 13, 24, 14, 24, 24, 20, 28, 12, 13, 15, 24, 16, 11];

    public async Task<List<AgentDocumentDto>> DocumentsAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, INfaDocumentService documents, CancellationToken ct)
    {
        var (total, rows) = await ListAsync(user, f, fy, 10, ct);
        var result = new List<AgentDocumentDto>();
        foreach (var row in rows)
        {
            var extra = await db.QueryFirstOrDefaultAsync(
                "SELECT ISNULL(BU.NB_DESC,'') BUSINESS, A.NDM_BUDGET, " +
                "(SELECT MAX(F.NFA_ACTION_DATE) FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9) APPROVED_ON, " +
                "(SELECT COUNT(1) FROM NFA_ATTACHEMENTS AT WHERE AT.NA_DOCUMENT_NO = A.NDM_DOCUMENT_NO) ATTACHMENTS " +
                "FROM NFA_DOCUMENT_MASTER A LEFT JOIN NFA_BUSINESS BU ON BU.NB_CODE = A.NDM_BUSINESS WHERE A.NDM_DOCUMENT_NO = @Doc",
                r => (Business: r.Str("BUSINESS"), Budget: r.Int("NDM_BUDGET"), Approved: r.Date("APPROVED_ON"), Att: r.Int("ATTACHMENTS")),
                new { Doc = row.DocumentNo }, ct: ct);
            var levels = await documents.ApprovalsAsync(row.DocumentNo, ct);
            result.Add(new AgentDocumentDto(row, extra.Business ?? string.Empty,
                extra.Budget == 1 ? "Budgeted" : extra.Budget == 2 ? "Unbudgeted" : string.Empty, extra.Approved, extra.Att, levels));
        }
        _ = total;
        return result;
    }

    /// <summary>Stored NDM_DOC_YEAR values grouped by FY start year (handles "2025-26", "2526", "FY26").</summary>
    public async Task<Dictionary<int, List<string>>> FinancialYearsAsync(CancellationToken ct)
    {
        var values = await db.QueryAsync("SELECT DISTINCT NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER WHERE NDM_DOC_YEAR IS NOT NULL", r => r.Str("NDM_DOC_YEAR"), ct: ct);
        return values.Select(v => (Start: AgentQueryParser.FyStartFromStored(v), Value: v)).Where(x => x.Start is not null)
            .GroupBy(x => x.Start!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Value).ToList());
    }

    public async Task<List<(int Id, string Name)>> PlantsAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT NOU_CODE, NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_ACTIVE > 0", r => (r.Int("NOU_CODE"), r.Str("NOU_OU_DESC")), ct: ct);

    /// <summary>Active users whose name, login or mail contains the text (max 25).</summary>
    public async Task<List<(long Id, string Name)>> FindUsersAsync(string text, CancellationToken ct)
    {
        var t = LookupService.EscapeLike(text.Trim());
        return await db.QueryAsync(
            "SELECT TOP(25) NUM_USER_ID, NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_NAME LIKE @Any ESCAPE '\\' OR NUM_USER_WITHOUT_DOMAIN LIKE @Start ESCAPE '\\' " +
            "OR NUM_USER_MAIL LIKE @Start ESCAPE '\\' ORDER BY NUM_USER_ACTIVE DESC, NUM_USER_NAME",
            r => (r.Long("NUM_USER_ID"), r.Str("NUM_USER_NAME")), new { Any = "%" + t.Replace(' ', '%') + "%", Start = t.Replace(' ', '.') + "%" }, ct: ct);
    }

    private static AgentRowDto MapRow(DbDataReader r) => new(
        r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_DOC_NUMBER"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), r.Date("NDM_CR_DATE"),
        r.Str("NDM_CR_LOGIN"), r.Str("OU_NAME"), r.Str("DEPT_NAME"), r.Str("NFA_TYPE"), r.Str("DOC_TYPE"), r.Dec("NDM_PROPOSAL_COST"),
        r.Int("ST"), StatusText(r.Int("ST")), r.Str("PENDING_WITH"));

    private static DateTime? Date(string? v) =>
        DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
