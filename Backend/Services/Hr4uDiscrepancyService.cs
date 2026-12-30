using System.Globalization;
using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>
/// Discrepancies between HR4U and NFA: NFA_HR4U_DISCREPANCY holds the problems of the last synchronisation. The report goes by mail as an Excel file to
/// the active users who have Rule 12 (Unit MDM: rows of the own operating unit) or Rule 13 (Universal MDM:
/// one file with all units). NFA_HR4U_RECIPIENTS adds addresses that are not NFA users (NHR_OU = 0: all units). In DEV / QA only the addresses of Notifications:RecipientOverride get the mails.
/// </summary>
public sealed class Hr4uDiscrepancyService(IDbExecutor db, IOptions<NotificationOptions> mail, IOptions<ApplicationOptions> app, TimeProvider clock, ILogger<Hr4uDiscrepancyService> logger) : IHr4uDiscrepancyService
{
    // Also shown on the Scheduler screen.
    internal const string RowsSql =
        "SELECT D.NHD_RUN_DATE, D.NHD_EMP_CODE, D.NHD_NAME, D.NHD_MAIL, D.NHD_OU, ISNULL(O.NOU_OU_DESC, '') NOU_OU_DESC, D.NHD_OU_TEXT, D.NHD_DEPARTMENT, D.NHD_RESULT, D.NHD_FIELD, D.NHD_VALUE, D.NHD_PROBLEM " +
        "FROM NFA_HR4U_DISCREPANCY D LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = D.NHD_OU ORDER BY O.NOU_OU_DESC, D.NHD_NAME, D.NHD_ID";
    internal const string RecipientsSql = "SELECT NHR_OU, NHR_NAME, NHR_MAIL FROM NFA_HR4U_RECIPIENTS WHERE NHR_ACTIVE = 1 ORDER BY NHR_OU, NHR_ID";
    /// <summary>MDM users: Rule 12 = own operating unit, Rule 13 = all units (OU 0). Given directly or by the user type.</summary>
    internal static readonly string RuleRecipientsSql =
        "SELECT CASE WHEN X.NRM_CODE = '" + RuleCodes.UniversalMdm + "' THEN 0 ELSE X.OU END NHR_OU, X.NUM_USER_NAME NHR_NAME, X.NUM_USER_MAIL NHR_MAIL FROM (" +
        "SELECT M.NRM_CODE, U.NUM_USER_NAME, U.NUM_USER_MAIL, ISNULL(TRY_CONVERT(int, U.NUM_USER_OU), 0) OU FROM NFA_RULE_MASTER M JOIN NFA_USER_MASTER U ON U.NUM_USER_ACTIVE = 1 " +
        "WHERE M.NRM_ACTIVE = 1 AND M.NRM_CODE IN ('" + RuleCodes.UnitMdm + "', '" + RuleCodes.UniversalMdm + "') AND " + UserDirectory.AssignedSql.Replace("@Uid", "U.NUM_USER_ID") + ") X " +
        "WHERE X.NRM_CODE = '" + RuleCodes.UniversalMdm + "' OR X.OU > 0 ORDER BY 1, 2";
    private const int Batch = 100;

    internal sealed record Row(DateTime Run, string Code, string Name, string Mail, int OuId, string Unit, string Hr4uUnit, string Department, string Result, string Field, string Value, string Problem);

    public Task SaveAsync(IReadOnlyCollection<Hr4uIssue> issues, CancellationToken ct) =>
        db.InTransactionAsync(async s =>
        {
            var run = clock.GetLocalNow().DateTime;
            await s.ExecuteAsync("DELETE FROM NFA_HR4U_DISCREPANCY", ct: ct);
            foreach (var part in issues.Chunk(Batch))
            {
                var p = new DbParams().Add("Run", run);
                var values = part.Select((i, n) =>
                {
                    p.Add($"C{n}", Cut(i.EmployeeCode, 50)).Add($"N{n}", Cut(i.Name, 200)).Add($"M{n}", Cut(i.Email, 200)).Add($"O{n}", i.OuId).Add($"T{n}", Cut(i.OuText, 200)).Add($"D{n}", Cut(i.Department, 250))
                     .Add($"R{n}", Cut(i.Result, 30)).Add($"F{n}", Cut(i.Field, 50)).Add($"V{n}", Cut(i.Hr4uValue, 400)).Add($"P{n}", Cut(i.Problem, 500));
                    return $"(@Run, @C{n}, @N{n}, @M{n}, @O{n}, @T{n}, @D{n}, @R{n}, @F{n}, @V{n}, @P{n})";
                }).ToList();
                await s.ExecuteAsync("INSERT INTO NFA_HR4U_DISCREPANCY (NHD_RUN_DATE, NHD_EMP_CODE, NHD_NAME, NHD_MAIL, NHD_OU, NHD_OU_TEXT, NHD_DEPARTMENT, NHD_RESULT, NHD_FIELD, NHD_VALUE, NHD_PROBLEM) VALUES " + string.Join(", ", values), p, ct: ct);
            }
            return true;
        }, ct: ct);

    private static string Cut(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];

    private async Task<List<Row>> RowsAsync(CancellationToken ct) => await db.QueryAsync(RowsSql, r => new Row(r.Date("NHD_RUN_DATE") ?? DateTime.MinValue, r.Str("NHD_EMP_CODE"), r.Str("NHD_NAME"), r.Str("NHD_MAIL"), r.Int("NHD_OU"),
        r.Str("NOU_OU_DESC"), r.Str("NHD_OU_TEXT"), r.Str("NHD_DEPARTMENT"), r.Str("NHD_RESULT"), r.Str("NHD_FIELD"), r.Str("NHD_VALUE"), r.Str("NHD_PROBLEM")), ct: ct);

    public async Task<IReadOnlyList<NFA.Api.DTOs.Hr4uDiscrepancyDto>> ListAsync(int? onlyOu, bool notSaved, CancellationToken ct) =>
        (await RowsAsync(ct)).Where(r => (onlyOu is null || r.OuId == onlyOu) && (!notSaved || r.Result == "Not saved"))
            .Select(r => new NFA.Api.DTOs.Hr4uDiscrepancyDto(r.Run, r.Code, r.Name, r.Mail, r.Unit, r.Hr4uUnit, r.Department, r.Result, r.Field, r.Value, r.Problem)).ToList();

    public async Task<(byte[] Content, string FileName)> WorkbookAsync(CancellationToken ct, int? onlyOu = null)
    {
        var rows = await RowsAsync(ct);
        if (onlyOu is not null) rows = rows.Where(r => r.OuId == onlyOu).ToList();
        if (rows.Count == 0) throw new BusinessRuleException("There are no discrepancies from the last HR4U synchronisation.");
        var unit = onlyOu is null ? null : rows[0].Unit;
        return (Workbook(rows, unit ?? "All operating units", clock.GetLocalNow().DateTime), FileName(unit, rows[0].Run));
    }

    public async Task<string> SendAsync(CancellationToken ct)
    {
        var o = mail.Value;
        if (!o.Enabled) return "Mails are switched off (Notifications:Enabled).";
        if (string.IsNullOrWhiteSpace(o.SmtpHost)) throw new BusinessRuleException("No mail server is set (Notifications:SmtpHost).");
        JobProgress.Step(SchedulerTasks.ReadDiscrepancies);
        var rows = await RowsAsync(ct);
        if (rows.Count == 0) return "No discrepancies from the last synchronisation; no mail is needed.";
        static (int Ou, string Name, string Mail) Recipient(System.Data.Common.DbDataReader r) => (r.Int("NHR_OU"), r.Str("NHR_NAME"), r.Str("NHR_MAIL").Trim());
        var recipients = (await db.QueryAsync(RuleRecipientsSql, Recipient, new { Admin = app.Value.AdminUserType }, ct: ct)).Concat(await db.QueryAsync(RecipientsSql, Recipient, ct: ct))
            .Where(r => MailAddress.TryCreate(r.Mail, out _) || Problem(r.Mail, "Not a valid e-mail address")).ToList();
        if (recipients.Count == 0) return $"{rows.Count} discrepancies, but there is no active recipient. Give Rule 12 (Unit MDM) or Rule 13 (Universal MDM) to users: Administration → Rules.";

        var universal = recipients.Where(r => r.Ou <= 0).Select(r => r.Mail).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var mails = new List<(string Scope, List<Row> Rows, List<string> To, int? Ou)>();
        if (universal.Count > 0) mails.Add(("All operating units", rows, universal, null));
        foreach (var g in recipients.Where(r => r.Ou > 0).GroupBy(r => r.Ou))
        {
            var own = rows.Where(r => r.OuId == g.Key).ToList();
            var to = g.Select(r => r.Mail).Except(universal, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (own.Count > 0 && to.Count > 0) mails.Add((own[0].Unit.Length > 0 ? own[0].Unit : $"Unit {g.Key}", own, to, g.Key));
        }

        JobProgress.Step(SchedulerTasks.SendReport);
        int sent = 0, position = 0;
        using var smtp = new SmtpClient(o.SmtpHost, o.SmtpPort) { EnableSsl = o.EnableSsl };
        foreach (var m in mails)
        {
            JobProgress.Count(position++, mails.Count);
            using var msg = Message(o, m.Scope, m.Rows, m.To);
            if (msg.To.Count + msg.CC.Count == 0) { Problem(m.Scope, "Not sent: Notifications:RecipientOverride is Dummy, but has no valid address"); continue; }
            using var file = new MemoryStream(Workbook(m.Rows, m.Scope, clock.GetLocalNow().DateTime));
            msg.Attachments.Add(new Attachment(file, FileName(m.Ou is null ? null : m.Scope, m.Rows[0].Run), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
            try { await smtp.SendMailAsync(msg, ct); sent++; }
            catch (SmtpException ex)
            {
                logger.LogError(ex, "HR4U discrepancy report for {Scope} could not be sent", m.Scope);
                Problem(m.Scope, $"The mail could not be sent: {ex.Message}");
            }
        }
        if (sent == 0 && mails.Count > 0) throw new BusinessRuleException("The report could not be sent. The reason is in the problems of this run.");
        var covered = universal.Count > 0 ? [] : rows.Select(r => r.OuId).Distinct().Except(recipients.Select(r => r.Ou)).ToList();
        return $"{sent} mail(s) with {rows.Count} discrepancies sent." + (covered.Count > 0 ? $" {covered.Count} operating unit(s) have no recipient." : string.Empty);
    }

    private static bool Problem(string subject, string text) { JobProgress.Problem(subject, text); return false; }

    internal static MailMessage Message(NotificationOptions o, string scope, List<Row> rows, IEnumerable<string> to)
    {
        static string H(string s) => WebUtility.HtmlEncode(s);
        var employees = rows.Select(r => r.Code).Distinct().Count();
        var fields = string.Concat(rows.GroupBy(r => r.Field).OrderByDescending(g => g.Count()).Take(8).Select(g => $"<tr><td style=\"border:1px solid #bfc9da;padding:4px 10px\">{H(g.Key)}</td><td style=\"border:1px solid #bfc9da;padding:4px 10px;text-align:right\">{g.Count()}</td></tr>"));
        var msg = new MailMessage
        {
            From = new MailAddress(o.FromAddress, o.FromName), IsBodyHtml = true,
            Subject = MailDispatcher.OneLine($"NFA: HR4U discrepancy report {rows[0].Run.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)} – {scope}"),
            Body = $"<div style=\"font-family:Calibri,Arial,sans-serif;font-size:14px\"><p>Dear colleague,</p><p>The last HR4U synchronisation found <b>{rows.Count}</b> discrepancies for <b>{employees}</b> employees ({H(scope)}). " +
                "The attached Excel file lists each employee with the problem and what has to be corrected.</p>" +
                $"<table style=\"border-collapse:collapse;font-size:13px\"><tr style=\"background:#1f3864;color:#fff\"><th style=\"padding:4px 10px;text-align:left\">Field</th><th style=\"padding:4px 10px\">Discrepancies</th></tr>{fields}</table>" +
                "<p>Please correct the data in HR4U, or in NFA under Administration → User Maintenance and Master Maintenance.</p><p style=\"color:#666;font-size:12px\">This is an automatic mail of the Note For Approval application.</p></div>",
        };
        MailDispatcher.Address(msg, o, to);
        return msg;
    }

    private static string FileName(string? unit, DateTime run) =>
        $"HR4U_Discrepancy_{(unit is null ? "All_Units" : string.Concat(unit.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')).Trim('_'))}_{run.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.xlsx";

    internal static byte[] Workbook(IReadOnlyList<Row> rows, string scope, DateTime now)
    {
        static string Unit(Row r) => r.Unit.Length > 0 ? r.Unit : "Not known";
        var note = $"{scope}  |  Synchronisation {rows[0].Run.ToString("dd-MMM-yyyy HH:mm", CultureInfo.InvariantCulture)}  |  Report {now.ToString("dd-MMM-yyyy HH:mm", CultureInfo.InvariantCulture)}";
        var summary = rows.GroupBy(r => (Unit: Unit(r), r.Field)).OrderBy(g => g.Key.Unit, StringComparer.OrdinalIgnoreCase).ThenByDescending(g => g.Count())
            .Select(g => (IReadOnlyList<object?>)[g.Key.Unit, g.Key.Field, g.Select(r => r.Code).Distinct().Count(), g.Count(), g.Count(r => r.Result == "Not saved"), Action(g.Key.Field)]).ToList();
        summary.Add(["Total", "", rows.Select(r => r.Code).Distinct().Count(), rows.Count, rows.Count(r => r.Result == "Not saved"), ""]);
        return XlsxWriter.Write(
        [
            new XlsxSheet("Summary", "HR4U discrepancy report", note,
                [new("Operating Unit", 28), new("Field", 18), new("Employees", 12), new("Discrepancies", 14), new("Not in NFA", 12), new("What to do", 70, Wrap: true)], summary, Total: true),
            new XlsxSheet("Discrepancies", "Discrepancies per employee", note,
                [new("Employee Code", 15), new("Name", 30), new("E-mail", 36), new("Operating Unit", 22), new("Unit in HR4U", 24), new("Department in HR4U", 28, Wrap: true), new("NFA User", 12), new("Field", 16), new("Value in HR4U", 28, Wrap: true), new("Problem", 60, Wrap: true)],
                rows.Select(r => (IReadOnlyList<object?>)[r.Code, r.Name, r.Mail, Unit(r), r.Hr4uUnit, r.Department, r.Result, r.Field, r.Value, r.Problem]).ToList()),
        ], now);
    }

    private static string Action(string field) => field switch
    {
        "Business" or "Operating unit" or "Department" or "Line" or "Designation" => $"Use the same text in HR4U and in the {field} master of NFA, or select the value in User Maintenance → Review user master.",
        "Employee code" => "Check the employee code in HR4U and in NFA (User Maintenance).",
        "E-mail" => "Two people have the same e-mail address: correct it in HR4U or in NFA.",
        "User" => "The user name is used by another NFA user, or the name is missing: correct it, then import the employee in Employee Sync, Sync Data.",
        "Status" => "Check in HR4U whether the employee is active, then set the NFA user to Active or Inactive.",
        "Name" => "The name is too long or missing: correct it in HR4U.",
        "Database" => "The NFA administrator corrects the reason given in the column Problem.",
        _ => "Please inform the NFA administrator.",
    };
}
