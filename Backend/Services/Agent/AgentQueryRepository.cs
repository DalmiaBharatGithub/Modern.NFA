using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Agent;

/// <summary>
/// SQL for NAFA. Every filter value is a parameter; the visibility rule of NFA Logs is always applied, and every statement goes through <see cref="AgentReadOnlyDb"/>.
/// Status: 0 draft, 1 under approval (flags 1/2), 5 rejected, 7 returned (change mode &gt; 0), 9 approved.
/// </summary>
public sealed class AgentQueryRepository(AgentReadOnlyDb db, INfaLogService logs, IOptions<ApplicationOptions> app)
{
    /// <summary>In Lacs; a text that is no number counts as empty.</summary>
    private const string Cost = "TRY_CONVERT(decimal(18,2), A.NDM_PROPOSAL_COST)";

    private const string Base =
        "SELECT A.NDM_DOCUMENT_NO, A.NDM_DOC_NUMBER, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR, A.NDM_CR_DATE, A.NDM_CH_DATE, A.NDM_USER_ID, A.NDM_CR_LOGIN, " + Cost + " NDM_PROPOSAL_COST, " +
        "ISNULL((SELECT TOP(1) BB.NB_DESC FROM NFA_BUSINESS BB WHERE BB.NB_CODE = A.NDM_BUSINESS), '') BUSINESS, " +
        "A.NDM_OU, A.NDM_BUDGET, A.NDM_BUSINESS, ISNULL(B.NOU_OU_DESC,'') OU_NAME, ISNULL(C.DEP_NAME, '') DEPT_NAME, " +
        "ISNULL(D.NDM_DESC,'') NFA_TYPE, ISNULL(E.NDT_DESC,'') DOC_TYPE, " +
        "CASE WHEN ISNULL(S.CHG,0) > 0 AND ISNULL(S.FLAG,0) NOT IN (5,9) THEN 7 WHEN ISNULL(S.FLAG,0) IN (1,2) THEN 1 ELSE ISNULL(S.FLAG,0) END ST, " +
        "(SELECT TOP(1) UPPER(U.NUM_USER_NAME) FROM NFA_FOR_APPROVAL P JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = P.NFA_APPROVER_ID " +
        "  WHERE P.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND P.NFA_ACTION_FLAG = 1 ORDER BY P.NFA_ID) PENDING_WITH " +
        "FROM NFA_DOCUMENT_MASTER A " +
        "JOIN NFA_DOCUMENT_TYPE E ON A.NDM_DOCUMENT_TYPE = E.NDT_CODE " +
        "LEFT JOIN NFA_DOCTYP_MST D ON E.FK_NDM_CODE = D.NDM_CODE " +
        "LEFT JOIN NFA_OPERATING_UNITS B ON A.NDM_OU = B.NOU_CODE " +
        "LEFT JOIN NFA_V_DEPARTMENT C ON A.NDM_PR_GROUP = C.DEP_CODE " +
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
        if (OuAccess.Clause(user.UserId, ctx, app.Value.AdminUserType, AccessArea.FindNfa, p) is { } visible) w.Add(visible);

        if (!string.IsNullOrWhiteSpace(f.DocumentNo)) { w.Add("A.NDM_DOCUMENT_NO = @DocNo"); p.Add("DocNo", f.DocumentNo.Trim()); }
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
        if (Date(f.FromDate) is { } from) { w.Add($"{(f.ByChangeDate ? "A.NDM_CH_DATE" : "A.NDM_CR_DATE")} >= @From"); p.Add("From", from); }
        if (Date(f.ToDate) is { } to) { w.Add($"{(f.ByChangeDate ? "A.NDM_CH_DATE" : "A.NDM_CR_DATE")} < @To"); p.Add("To", to.AddDays(1)); }
        if (f.MinCost is { } min) { w.Add($"{Cost} {(f.MinCostOver ? ">" : ">=")} @MinCost"); p.Add("MinCost", min); }
        if (f.MaxCost is { } max) { w.Add($"{Cost} {(f.MaxCostUnder ? "<" : "<=")} @MaxCost"); p.Add("MaxCost", max); }
        void In(string column, string name, List<AgentNameDto> chosen) { if (chosen.Count > 0) w.Add($"{column} IN ({p.AddList(name, chosen.Take(50).Select(x => x.Id))})"); }
        In("E.FK_NDM_CODE", "Ty", f.Types);
        In("A.NDM_DOCUMENT_TYPE", "Dt", f.DocTypes);
        In("A.NDM_PR_GROUP", "De", f.Departments);
        In("A.NDM_BUSINESS", "Bu", f.Businesses);
        if (f.Budget is { } budget) { w.Add("A.NDM_BUDGET = @Budget"); p.Add("Budget", budget); }
        if (f.Strategy is { } strategy) { w.Add("A.NDM_RELSTR_ID = @Strategy"); p.Add("Strategy", strategy); }
        if (!string.IsNullOrWhiteSpace(f.Reference)) { w.Add("A.NDM_REF_PRPOPOSAL LIKE @Ref ESCAPE '\\'"); p.Add("Ref", "%" + LookupService.EscapeLike(f.Reference.Trim()) + "%"); }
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

    /// <summary>What a count can be split by: title and column.</summary>
    private static (string Title, string Column) Group(string? by) => by switch
    {
        "department" => ("By department", "DEPT_NAME"),
        "type" => ("By NFA type", "NFA_TYPE"),
        "doctype" => ("By document type", "DOC_TYPE"),
        "business" => ("By business", "BUSINESS"),
        "creator" => ("By creator", "NDM_CR_LOGIN"),
        "budget" => ("By budget", "CASE NDM_BUDGET WHEN 1 THEN 'Budgeted' WHEN 2 THEN 'Unbudgeted' ELSE '' END"),
        "month" => ("By month of creation", "CONVERT(varchar(7), NDM_CR_DATE, 126)"),
        _ => ("By plant", "OU_NAME"),
    };

    private static string Order(AgentFilterDto f, string alias) => f.SortBy switch
    {
        "cost_desc" => $"{alias}.NDM_PROPOSAL_COST DESC, {alias}.NDM_DOCUMENT_NO",
        "cost_asc" => $"{alias}.NDM_PROPOSAL_COST, {alias}.NDM_DOCUMENT_NO",
        "oldest" => $"{alias}.NDM_CR_DATE, {alias}.NDM_DOCUMENT_NO",
        _ => $"{alias}.NDM_CR_DATE DESC, {alias}.NDM_DOCUMENT_NO",
    };

    public async Task<(int Total, List<AgentBreakdownDto> ByStatus, List<AgentBreakdownDto> ByGroup, string GroupTitle, AgentCostDto Cost)> CountAsync(
        CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        const string sums = "COUNT(*) N, SUM(ISNULL(NDM_PROPOSAL_COST, 0)) S";
        var byStatus = await db.QueryAsync($"SELECT ST, {sums}, MIN(ISNULL(NDM_PROPOSAL_COST, 0)) LO, MAX(ISNULL(NDM_PROPOSAL_COST, 0)) HI FROM ({inner}) Y GROUP BY ST ORDER BY N DESC",
            r => (St: r.Int("ST"), N: r.Int("N"), Sum: r.Dec("S"), Lo: r.Dec("LO"), Hi: r.Dec("HI")), p, ct);
        var total = byStatus.Sum(x => x.N);
        var sum = byStatus.Sum(x => x.Sum);
        var cost = total == 0 ? new AgentCostDto(0, 0, 0, 0) : new AgentCostDto(sum, Math.Round(sum / total, 2), byStatus.Min(x => x.Lo), byStatus.Max(x => x.Hi));
        var status = byStatus.Select(x => new AgentBreakdownDto(StatusText(x.St), x.N, x.Sum)).ToList();
        if (f.GroupBy == "status") return (total, status, [], string.Empty, cost);

        var (title, column) = Group(f.GroupBy);
        var month = f.GroupBy == "month";
        var groups = await db.QueryAsync(
            $"SELECT TOP({(f.GroupBy is null ? 10 : 30)}) G, {sums} FROM (SELECT {column} G, NDM_PROPOSAL_COST FROM ({inner}) Y) V GROUP BY G ORDER BY {(month ? "G" : "S DESC, N DESC")}",
            r => new AgentBreakdownDto(Label(r.Str("G"), month), r.Int("N"), r.Dec("S")), p, ct);
        return (total, status, groups, title, cost);
    }

    private static string Label(string text, bool month) =>
        text.Length == 0 ? "(not set)" : month && DateTime.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("MMM yyyy", CultureInfo.InvariantCulture) : text;

    public async Task<(int Total, List<AgentRowDto> Rows)> ListAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, int top, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        var total = Convert.ToInt32(await db.ScalarAsync($"SELECT COUNT(*) FROM ({inner}) Y", p, ct) ?? 0);
        top = Math.Min(top, f.Top ?? top);
        var rows = await db.QueryAsync($"SELECT TOP({top}) * FROM ({inner}) Y ORDER BY {Order(f, "Y")}", MapRow, p, ct);
        return (total, rows);
    }

    /// <param name="more">Further columns of NFA_DOCUMENT_MASTER (<see cref="MoreColumnsAsync"/>), added after <see cref="ExportHeaders"/>.</param>
    public async Task<List<object?[]>> ExportRowsAsync(CurrentUser user, AgentFilterDto f, IReadOnlyDictionary<int, List<string>> fy, IReadOnlyList<string> more, int top, CancellationToken ct)
    {
        var (where, p) = await BuildAsync(user, f, fy, ct);
        var inner = $"SELECT * FROM ({Base}{where}) Z {StatusWhere(f, p)}";
        return await db.QueryAsync(
            $"SELECT TOP({Math.Min(top, f.Top ?? top)}) Y.*, {string.Concat(more.Select(c => $"X.[{c}] [X_{c}], "))}" +
            "(SELECT MAX(F.NFA_ACTION_DATE) FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = Y.NDM_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9) APPROVED_ON, " +
            "(SELECT COUNT(1) FROM NFA_ATTACHEMENTS AT WHERE AT.NA_DOCUMENT_NO = Y.NDM_DOCUMENT_NO) ATTACHMENTS " +
            $"FROM ({inner}) Y JOIN NFA_DOCUMENT_MASTER X ON X.NDM_DOCUMENT_NO = Y.NDM_DOCUMENT_NO ORDER BY {Order(f, "Y")}",
            r => new object?[]
            {
                r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_DOC_NUMBER"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), r.Date("NDM_CR_DATE"),
                r.Str("NDM_CR_LOGIN"), r.Str("BUSINESS"), r.Str("OU_NAME"), r.Str("DEPT_NAME"), r.Str("NFA_TYPE"), r.Str("DOC_TYPE"),
                BudgetText(r.Int("NDM_BUDGET")),
                r.Dec("NDM_PROPOSAL_COST"), StatusText(r.Int("ST")), r.Str("PENDING_WITH"), r.Date("APPROVED_ON"), r.Int("ATTACHMENTS"),
            }.Concat(more.Select(c => Raw(r, "X_" + c))).ToArray(), p, ct);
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
            // A.*: the table can have columns that this program does not know; they are shown with their value.
            var extra = (await db.QueryAsync(
                "SELECT A.*, " +
                "(SELECT MAX(F.NFA_ACTION_DATE) FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND F.NFA_ACTION_FLAG = 9) APPROVED_ON, " +
                "(SELECT COUNT(1) FROM NFA_ATTACHEMENTS AT WHERE AT.NA_DOCUMENT_NO = A.NDM_DOCUMENT_NO) ATTACHMENTS " +
                "FROM NFA_DOCUMENT_MASTER A WHERE A.NDM_DOCUMENT_NO = @Doc",
                r => (Approved: r.Date("APPROVED_ON"), Att: r.Int("ATTACHMENTS"), Fields: MoreFields(r)), new { Doc = row.DocumentNo }, ct)).FirstOrDefault();
            var levels = await documents.ApprovalsAsync(row.DocumentNo, ct);
            result.Add(new AgentDocumentDto(row, row.Business, row.Budget, extra.Approved, extra.Att, levels) { Fields = extra.Fields ?? [] });
        }
        _ = total;
        return result;
    }

    private static string BudgetText(int budget) => budget switch { 1 => "Budgeted", 2 => "Unbudgeted", _ => string.Empty };

    // ------------------------------------------------------------------ all columns of NFA_DOCUMENT_MASTER

    /// <summary>Columns that the answer already shows under their own name.</summary>
    private static readonly HashSet<string> Shown = new(StringComparer.OrdinalIgnoreCase)
    {
        "NDM_CODE", "NDM_DOCUMENT_NO", "NDM_DOC_NUMBER", "NDM_PROPOSAL_TEXT", "NDM_DOC_YEAR", "NDM_CR_DATE", "NDM_CR_LOGIN", "NDM_USER_ID", "NDM_PROPOSAL_COST",
        "NDM_OU", "NDM_BUDGET", "NDM_BUSINESS", "NDM_PR_GROUP", "NDM_DOCUMENT_TYPE",
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NDM_INITIALS"] = "Initials", ["NDM_REF_PRPOPOSAL"] = "Linked proposal", ["NDM_RELSTR_ID"] = "Release strategy", ["NDM_CH_LOGIN"] = "Last changed by",
        ["NDM_CH_DATE"] = "Last changed on", ["NDM_GL_FLAG"] = "Gain / loss flag", ["NDM_SOU"] = "Unit of the creator", ["NDM_SPR_GROUP"] = "Department of the creator",
        ["NDM_DOC_STATUS"] = "Document status code",
    };

    /// <summary>"NDM_COST_CENTRE" is shown as "Cost centre".</summary>
    public static string ColumnLabel(string column)
    {
        if (Labels.TryGetValue(column, out var known)) return known;
        var s = Regex.Replace(column, "^NDM_", string.Empty, RegexOptions.IgnoreCase).Replace('_', ' ').Trim().ToLowerInvariant();
        return s.Length == 0 ? column : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>The columns of the table that have no place of their own in the answer.</summary>
    public async Task<List<string>> MoreColumnsAsync(CancellationToken ct) =>
        (await db.QueryAsync("SELECT C.name FROM sys.columns C JOIN sys.types T ON T.user_type_id = C.user_type_id WHERE C.object_id = OBJECT_ID('NFA_DOCUMENT_MASTER') " +
            "AND T.name NOT IN ('varbinary', 'binary', 'image', 'timestamp') ORDER BY C.column_id", r => r.Str("name"), null, ct))
        .Where(c => !Shown.Contains(c) && Regex.IsMatch(c, @"^\w+$")).ToList();

    private static List<AgentFieldDto> MoreFields(DbDataReader r)
    {
        var fields = new List<AgentFieldDto>();
        for (var i = 0; i < r.FieldCount; i++)
        {
            var name = r.GetName(i);
            if (Shown.Contains(name) || name is "APPROVED_ON" or "ATTACHMENTS") continue;
            var text = Raw(r, name) switch
            {
                null or byte[] => string.Empty,
                DateTime d => d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
                var v => r.Text(name) is { Length: > 300 } s ? s[..300] + "…" : Convert.ToString(v, CultureInfo.InvariantCulture)!.Trim(),
            };
            if (text.Length > 0) fields.Add(new AgentFieldDto(ColumnLabel(name), text));
        }
        return fields;
    }

    private static object? Raw(DbDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetValue(i);
    }

    // ------------------------------------------------------------------ names

    public async Task<AgentVocabulary> VocabularyAsync(CancellationToken ct)
    {
        Task<List<AgentNameDto>> Names(string sql) => db.QueryAsync(sql, r => new AgentNameDto(r.Int("C"), r.Str("D")), null, ct);
        var departments = await Names("SELECT DEP_CODE C, DEP_NAME D FROM NFA_V_DEPARTMENT");
        // The name used in HR4U leads to the same department.
        var other = await Names("SELECT NF_GROUP C, CAST(NF_FUNCTION_HRNM AS NVARCHAR(250)) D FROM NFA_FUNCTIONS WHERE NF_ACTIVE = 1");
        return new AgentVocabulary(await PlantsAsync(ct))
        {
            Departments = departments, DepartmentAliases = other,
            Types = await Names("SELECT NDM_CODE C, NDM_DESC D FROM NFA_DOCTYP_MST"),
            DocTypes = await Names("SELECT NDT_CODE C, NDT_DESC D FROM NFA_DOCUMENT_TYPE"),
            Businesses = await Names("SELECT NB_CODE C, NB_DESC D FROM NFA_BUSINESS"),
        };
    }

    /// <summary>Stored NDM_DOC_YEAR values grouped by FY start year (handles "2025-26", "2526", "FY26").</summary>
    public async Task<Dictionary<int, List<string>>> FinancialYearsAsync(CancellationToken ct)
    {
        var values = await db.QueryAsync("SELECT DISTINCT NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER WHERE NDM_DOC_YEAR IS NOT NULL", r => r.Str("NDM_DOC_YEAR"), null, ct);
        return values.Select(v => (Start: AgentQueryParser.FyStartFromStored(v), Value: v)).Where(x => x.Start is not null)
            .GroupBy(x => x.Start!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Value).ToList());
    }

    public async Task<List<(int Id, string Name)>> PlantsAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT NOU_CODE, NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_ACTIVE > 0", r => (r.Int("NOU_CODE"), r.Str("NOU_OU_DESC")), null, ct);

    /// <summary>Active users whose name, login or mail contains the text (max 25).</summary>
    public async Task<List<(long Id, string Name)>> FindUsersAsync(string text, CancellationToken ct)
    {
        var t = LookupService.EscapeLike(text.Trim());
        return await db.QueryAsync(
            "SELECT TOP(25) NUM_USER_ID, NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_NAME LIKE @Any ESCAPE '\\' OR NUM_USER_WITHOUT_DOMAIN LIKE @Start ESCAPE '\\' " +
            "OR NUM_USER_MAIL LIKE @Start ESCAPE '\\' ORDER BY NUM_USER_ACTIVE DESC, NUM_USER_NAME",
            r => (r.Long("NUM_USER_ID"), r.Str("NUM_USER_NAME")), new { Any = "%" + t.Replace(' ', '%') + "%", Start = t.Replace(' ', '.') + "%" }, ct);
    }

    private static AgentRowDto MapRow(DbDataReader r) => new(
        r.Str("NDM_DOCUMENT_NO"), r.Long("NDM_DOC_NUMBER"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), r.Date("NDM_CR_DATE"),
        r.Str("NDM_CR_LOGIN"), r.Str("OU_NAME"), r.Str("DEPT_NAME"), r.Str("NFA_TYPE"), r.Str("DOC_TYPE"), r.Dec("NDM_PROPOSAL_COST"),
        r.Int("ST"), StatusText(r.Int("ST")), r.Str("PENDING_WITH"),
        r.Str("BUSINESS"), BudgetText(r.Int("NDM_BUDGET")), r.Long("NDM_USER_ID"));

    private static DateTime? Date(string? v) =>
        DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
