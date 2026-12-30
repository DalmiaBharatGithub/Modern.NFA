using System.Globalization;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// logs.aspx (mstrSQL.getLogData). Every filter is a parameter (the legacy built IN-lists by string concatenation).
/// Visibility: <see cref="OuAccess"/> – administrators and universal approvers see all NFAs, everyone else the Operating Units
/// assigned in ACCESS_MGMT_TABLE.
/// </summary>
public sealed class NfaLogService(IDbExecutor db, IOptions<ApplicationOptions> app) : INfaLogService
{
    private const int MaxRows = 2000;

    public async Task<LogUserContextDto> UserContextAsync(CurrentUser user, CancellationToken ct)
    {
        var ctx = await db.QueryFirstOrDefaultAsync(
            "SELECT CASE WHEN NUM_SUPER_USER = 1 THEN @Admin ELSE ISNULL(NUM_USER_TYPE,0) END NUM_USER_TYPE, ISNULL(NUM_UNIT_UNIVERSAL_APVR,0) UU, ISNULL(NUM_UNIVERSAL_APVR,0) UA, NUM_USER_OU, NUM_USER_PRG, " +
            "(SELECT TOP(1) NDM_DOC_YEAR FROM NFA_DOCUMENT_MASTER ORDER BY NDM_CODE DESC) DEFAULT_FY FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid",
            r => new LogUserContextDto(r.Int("NUM_USER_TYPE"), PermissionRules.FlagOn(r.Int("UU")) ? 1 : 0, PermissionRules.FlagOn(r.Int("UA")) ? 1 : 0, r.Int("NUM_USER_OU"), r.Int("NUM_USER_PRG"), r.Str("DEFAULT_FY")),
            new { Uid = user.UserId, Admin = app.Value.AdminUserType }, ct: ct)
        ?? throw new UnauthorizedAppException("Your account is no longer active. Please contact your administrator.");
        return ctx with { RulesOff = await OuAccess.RulesOffAsync(db, ct) };
    }

    /// <summary>Operating Units the user may pick on a screen (all active units for ADMIN and universal approvers).</summary>
    public async Task<IReadOnlyList<OptionDto>> MyUnitsAsync(CurrentUser user, AccessArea area, CancellationToken ct)
    {
        var ctx = await UserContextAsync(user, ct);
        var all = OuAccess.AllUnits(ctx, app.Value.AdminUserType, area);
        return await db.QueryAsync(
            "SELECT O.NOU_CODE, O.NOU_OU_DESC FROM NFA_OPERATING_UNITS O WHERE " +
            (all ? "O.NOU_ACTIVE = 1 "
                 : $"EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE T WHERE T.AMT_USER_ID = @Uid AND T.AMT_OU = O.NOU_CODE AND T.AMT_ACTIVE = 1 AND T.{OuAccess.Column(area)} = 1) ") +
            "ORDER BY O.NOU_OU_DESC",
            r => new OptionDto(r.Int("NOU_CODE"), r.Str("NOU_OU_DESC")), new { Uid = user.UserId }, ct: ct);
    }

    public async Task<IReadOnlyList<LogRowDto>> SearchAsync(CurrentUser user, LogSearchRequest f, CancellationToken ct)
    {
        var ctx = await UserContextAsync(user, ct);
        var p = new DbParams();
        var w = new List<string>();

        if (OuAccess.Clause(user.UserId, ctx, app.Value.AdminUserType, OuAccess.Parse(f.Area), p) is { } visible) w.Add(visible);

        var numbers = (f.DocumentNos ?? string.Empty).Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var n) ? n : -1).ToList();
        if (numbers.Any(n => n < 0)) throw new BadRequestException("NFA numbers must be numeric, separated by commas.");
        if (numbers.Count > 0) w.Add($"A.NDM_DOC_NUMBER IN ({p.AddList("Num", numbers.Distinct())})");
        if (!string.IsNullOrWhiteSpace(f.Proposal)) { w.Add("A.NDM_PROPOSAL_TEXT LIKE @Prop ESCAPE '\\'"); p.Add("Prop", "%" + LookupService.EscapeLike(f.Proposal.Trim()) + "%"); }

        var dateType = f.DateType.FirstOrDefault();
        if (dateType is >= 1 and <= 3)
        {
            var from = ParseDate(f.FromDate) ?? throw new BadRequestException("Please select a valid from date.");
            var to = ParseDate(f.ToDate) ?? throw new BadRequestException("Please select a valid to date.");
            if (to < from) throw new BadRequestException("To date must be on or after from date.");
            p.Add("From", from).Add("To", to.AddDays(1));
            w.Add(dateType switch
            {
                1 => "A.NDM_CH_DATE >= @From AND A.NDM_CH_DATE < @To",
                2 => "A.NDM_DOCUMENT_NO IN (SELECT NFA_DOCUMENT_NO FROM NFA_FOR_APPROVAL WHERE NFA_RECEIVE_DATE >= @From AND NFA_RECEIVE_DATE < @To)",
                _ => "A.NDM_DOCUMENT_NO IN (SELECT NFA_DOCUMENT_NO FROM NFA_FOR_APPROVAL WHERE NFA_ACTION_DATE >= @From AND NFA_ACTION_DATE < @To)",
            });
        }

        var costFrom = ParseDecimal(f.CostFrom);
        var costTo = ParseDecimal(f.CostTo);
        if (costTo is > 0) { p.Add("CostFrom", costFrom ?? 0m).Add("CostTo", costTo); w.Add("A.NDM_PROPOSAL_COST BETWEEN @CostFrom AND @CostTo"); }

        if (f.FinancialYears.Count > 0) w.Add($"A.NDM_DOC_YEAR IN ({p.AddList("Fy", f.FinancialYears.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())})");
        if (f.Months.Count > 0) w.Add($"MONTH(A.NDM_CR_DATE) IN ({p.AddList("Mon", f.Months.Where(m => m is >= 1 and <= 12).Distinct())})");
        if (f.NfaTypes.Count > 0) w.Add($"A.NDM_DOCUMENT_TYPE IN (SELECT NDT_CODE FROM NFA_DOCUMENT_TYPE WHERE FK_NDM_CODE IN ({p.AddList("Nt", f.NfaTypes.Distinct())}))");
        if (f.DocumentTypes.Count > 0) w.Add($"A.NDM_DOCUMENT_TYPE IN ({p.AddList("Dt", f.DocumentTypes.Distinct())})");
        if (f.Statuses.Count > 0) w.Add($"ISNULL(F.NFA_ACTION_FLAG,0) IN ({p.AddList("St", f.Statuses.Distinct())})");
        if (f.Plants.Count > 0) w.Add($"A.NDM_OU IN ({p.AddList("Ou", f.Plants.Distinct())})");
        if (f.Departments.Count > 0) w.Add($"A.NDM_PR_GROUP IN ({p.AddList("Pr", f.Departments.Distinct())})");
        if (f.Creators.Count > 0) w.Add($"A.NDM_USER_ID IN ({p.AddList("Cr", f.Creators.Distinct())})");
        if (f.Approvers.Count > 0) w.Add($"A.NDM_DOCUMENT_NO IN (SELECT NFA_DOCUMENT_NO FROM NFA_FOR_APPROVAL WHERE NFA_APPROVER_ID IN ({p.AddList("Ap", f.Approvers.Distinct())}))");
        if (f.Collaborators.Count > 0) w.Add($"A.NDM_DOCUMENT_NO IN (SELECT NPR_DOCUMENT_NO FROM NFA_PEER_REVIEW WHERE NPR_INITIATOR_ID IN ({p.AddList("Ci", f.Collaborators.Distinct())}))");
        if (f.Reviewers.Count > 0) w.Add($"A.NDM_DOCUMENT_NO IN (SELECT NPR_DOCUMENT_NO FROM NFA_PEER_REVIEW WHERE NPR_REVIEWER_ID IN ({p.AddList("Cv", f.Reviewers.Distinct())}))");

        var sql =
            // NFA_DOCUMENT_MASTER is the ONLY driving table; lookup descriptions are scalar subqueries so the
            // result is exactly one row per document (the old comma-joins multiplied rows when a lookup code
            // matched more than one row, which produced the duplicate entries in Find NFA and the reports).
            $"SELECT TOP({MaxRows}) A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR, A.NDM_CH_DATE, A.NDM_CR_DATE, " +
            "(SELECT TOP(1) NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = A.NDM_OU) NOU_OU_DESC, " +
            DepartmentSql.NameOf("A.NDM_PR_GROUP") + " DEP_NAME, " +
            "(SELECT TOP(1) D.NDM_DESC FROM NFA_DOCTYP_MST D JOIN NFA_DOCUMENT_TYPE E ON E.FK_NDM_CODE = D.NDM_CODE WHERE E.NDT_CODE = A.NDM_DOCUMENT_TYPE) NDM_DESC, " +
            "(SELECT TOP(1) NDT_DESC FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = A.NDM_DOCUMENT_TYPE) NDT_DESC, " +
            "(CASE WHEN A.NDM_BUDGET = 1 THEN 'BUDGETED' ELSE 'UNBUDGETED' END) NDM_BUDGET, A.NDM_PROPOSAL_COST, A.NDM_CR_LOGIN, " +
            "ISNULL(F.DOC_STATUS,'DRAFT') DOC_STATUS, ISNULL(F.NFA_ACTION_FLAG,0) NFA_ACTION_FLAG, ISNULL(XP1.CHKATTACHMENT,0) ATTACHMENT, " +
            "(SELECT TOP(1) D.NDM_INITIALS FROM NFA_DOCTYP_MST D JOIN NFA_DOCUMENT_TYPE E ON E.FK_NDM_CODE = D.NDM_CODE WHERE E.NDT_CODE = A.NDM_DOCUMENT_TYPE) NDM_INITIALS " +
            "FROM NFA_DOCUMENT_MASTER A " +
            "LEFT OUTER JOIN (SELECT NA_DOCUMENT_NO, COUNT(NA_CODE) CHKATTACHMENT FROM NFA_ATTACHEMENTS GROUP BY NA_DOCUMENT_NO) XP1 ON (XP1.NA_DOCUMENT_NO = A.NDM_DOCUMENT_NO) " +
            "LEFT OUTER JOIN (SELECT A2.NFA_DOCUMENT_NO, IIF(A2.NFA_CHANGE_MODE <= 0, A1.NDS_DESCRIPTION, 'RETURNED') DOC_STATUS, IIF(A2.NFA_CHANGE_MODE <= 0, A2.NFA_ACTION_FLAG, 7) NFA_ACTION_FLAG " +
            "  FROM NFA_DOCUMENT_STATUS A1, (SELECT NFA_DOCUMENT_NO, MAX(ISNULL(NFA_ACTION_FLAG,0)) NFA_ACTION_FLAG, MAX(ISNULL(NFA_CHANGE_MODE,0)) NFA_CHANGE_MODE FROM NFA_FOR_APPROVAL GROUP BY NFA_DOCUMENT_NO) A2 " +
            "  WHERE A1.NDS_CODE = A2.NFA_ACTION_FLAG) F ON (A.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO) " +
            "WHERE 1 = 1 " +
            string.Concat(w.Select(x => "AND " + x + " ")) +
            "ORDER BY A.NDM_DOC_YEAR DESC, A.NDM_CH_DATE DESC";

        return await db.QueryAsync(sql, r => new LogRowDto(
            r.Str("NDM_DOCUMENT_NO"), r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_DOC_YEAR"), r.Date("NDM_CH_DATE") ?? r.Date("NDM_CR_DATE"),
            r.Str("NOU_OU_DESC"), r.Str("DEP_NAME"), r.Str("NDM_DESC"), r.Str("NDT_DESC"), r.Str("NDM_BUDGET"), r.Dec("NDM_PROPOSAL_COST"),
            r.Str("NDM_CR_LOGIN"), r.Int("NFA_ACTION_FLAG"), r.Str("DOC_STATUS"), r.Int("ATTACHMENT"), r.Str("NDM_INITIALS"), r.Date("NDM_CR_DATE")), p, ct: ct);
    }

    /// Per-stage approval timeline for the given documents (Status Summary detail, "O-O-O-O" holding days).
    /// One row per approver level (level > 0), ordered by document then level. Holding days = receive → action
    /// (or receive → today while the stage is still pending).
    public async Task<IReadOnlyList<ReportStageDto>> StagesAsync(CurrentUser user, IReadOnlyList<long> documentNos, CancellationToken ct)
    {
        var docs = documentNos.Distinct().ToList();
        if (docs.Count == 0) return System.Array.Empty<ReportStageDto>();
        var p = new DbParams();
        // The client sends running numbers (NDM_DOC_NUMBER); only documents the user may see in the reports are returned.
        var inList = p.AddList("Doc", docs);
        var visible = OuAccess.Clause(user.UserId, await UserContextAsync(user, ct), app.Value.AdminUserType, AccessArea.Report, p);
        var sql =
            "SELECT B.NFA_DOCUMENT_NO, B.NFA_APPROVER_LEVEL, " +
            "ISNULL((SELECT TOP(1) NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_ID = B.NFA_APPROVER_ID), CONVERT(VARCHAR(20), B.NFA_APPROVER_ID)) NFA_APPROVER_NAME, " +
            "B.NFA_RECEIVE_DATE, B.NFA_ACTION_DATE, B.NFA_ACTION_FLAG, " +
            "DATEDIFF(DAY, B.NFA_RECEIVE_DATE, ISNULL(B.NFA_ACTION_DATE, GETDATE())) HOLDING_DAYS " +
            $"FROM NFA_FOR_APPROVAL B JOIN NFA_DOCUMENT_MASTER A ON A.NDM_DOCUMENT_NO = B.NFA_DOCUMENT_NO WHERE A.NDM_DOC_NUMBER IN ({inList}) AND B.NFA_APPROVER_LEVEL > 0 " +
            (visible is null ? string.Empty : $"AND {visible} ") +
            "ORDER BY B.NFA_DOCUMENT_NO, B.NFA_APPROVER_LEVEL";
        return await db.QueryAsync(sql, r => new ReportStageDto(
            r.Str("NFA_DOCUMENT_NO"), r.Int("NFA_APPROVER_LEVEL"), r.Str("NFA_APPROVER_NAME"),
            r.Date("NFA_RECEIVE_DATE"), r.Date("NFA_ACTION_DATE"), r.Int("HOLDING_DAYS"), r.Int("NFA_ACTION_FLAG")), p, ct: ct);
    }

    /// <summary>Requirement 6 — Activity Log Report over NFA_WORKFLOW_AUDIT, filtered and ordered chronologically
    /// per document. Respects the same visibility rules as the log search.</summary>
    public async Task<IReadOnlyList<ActivityLogRowDto>> ActivityLogAsync(CurrentUser user, ActivityLogFilter f, CancellationToken ct)
    {
        var ctx = await UserContextAsync(user, ct);
        var p = new DbParams();
        var w = new List<string>();
        if (OuAccess.Clause(user.UserId, ctx, app.Value.AdminUserType, AccessArea.ActivityLog, p) is { } visible) w.Add(visible);

        if (!string.IsNullOrWhiteSpace(f.DocumentNo))
        {
            if (!long.TryParse(f.DocumentNo.Trim(), out var dn)) throw new BadRequestException("Document number must be numeric.");
            w.Add("A.NDM_DOC_NUMBER = @DocNum"); p.Add("DocNum", dn);
        }
        if (f.OperatingUnit is > 0) { w.Add("A.NDM_OU = @Ou"); p.Add("Ou", f.OperatingUnit.Value); }
        if (!string.IsNullOrWhiteSpace(f.ActivityType)) { w.Add("W.NWA_EVENT = @Event"); p.Add("Event", f.ActivityType.Trim()); }
        if (f.UserId is > 0) { w.Add("W.NWA_PERFORMED_BY = @ActUser"); p.Add("ActUser", f.UserId.Value); }
        if (!string.IsNullOrWhiteSpace(f.Status)) { w.Add("W.NWA_NEW_STATUS LIKE @Status"); p.Add("Status", "%" + LookupService.EscapeLike(f.Status.Trim()) + "%"); }

        var from = ParseDate(f.FromDate);
        var to = ParseDate(f.ToDate);
        if (from is not null && to is not null && to < from) throw new BadRequestException("To date must be on or after from date.");
        if (from is not null) { w.Add("W.NWA_DATE >= @From"); p.Add("From", from.Value); }
        if (to is not null) { w.Add("W.NWA_DATE < @To"); p.Add("To", to.Value.AddDays(1)); }

        var sql =
            $"SELECT TOP({MaxRows * 3}) W.NWA_DOCUMENT_NO, W.NWA_DOCUMENT_NAME, W.NWA_EVENT, W.NWA_DESCRIPTION, " +
            "ISNULL(W.NWA_PERFORMED_BY_NAME,'') NWA_PERFORMED_BY_NAME, W.NWA_FROM_NAME, W.NWA_TO_NAME, " +
            "CONVERT(VARCHAR, W.NWA_DATE, 120) NWA_DATE, ISNULL(W.NWA_NEW_STATUS,'') NWA_NEW_STATUS, " +
            "ISNULL((SELECT TOP(1) NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = A.NDM_OU),'') OU_NAME " +
            "FROM NFA_WORKFLOW_AUDIT W JOIN NFA_DOCUMENT_MASTER A ON A.NDM_DOCUMENT_NO = W.NWA_DOCUMENT_NO " +
            "WHERE 1 = 1 " + string.Concat(w.Select(x => "AND " + x + " ")) +
            "ORDER BY W.NWA_DOCUMENT_NO DESC, W.NWA_CODE ASC";
        return await db.QueryAsync(sql, r => new ActivityLogRowDto(
            r.Str("NWA_DOCUMENT_NO"), r.Text("NWA_DOCUMENT_NAME"), r.Str("NWA_EVENT"), r.Text("NWA_DESCRIPTION"),
            r.Str("NWA_PERFORMED_BY_NAME"), r.StrOrNull("NWA_FROM_NAME"), r.StrOrNull("NWA_TO_NAME"),
            r.Str("NWA_DATE"), r.Str("NWA_NEW_STATUS"), r.Str("OU_NAME")), p, ct: ct);
    }

    private static DateTime? ParseDate(string? v) =>
        DateTime.TryParseExact((v ?? string.Empty).Trim(), ["yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static decimal? ParseDecimal(string? v) =>
        decimal.TryParse((v ?? string.Empty).Replace(",", string.Empty).Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
}
