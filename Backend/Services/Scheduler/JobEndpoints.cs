using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;
using MySqlConnector;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Scheduler;

/// <summary>
/// Sources and destinations of the built-in tasks, for the Scheduler screen: the statements and requests that the services really use, and a test of those that only read.
/// Nothing can be changed here: the browser sends the id of an entry, never a statement or an address. User names and passwords are not part of any answer.
/// </summary>
public sealed class JobEndpoints(IDbExecutor db, IDbConnectionFactory factory, IConfiguration configuration, IEmployeeMasterSource hr4u, IEmployeeMirrorStore mirror, IOracleEmployeeService oracle,
    IOptions<EmployeeMasterOptions> employee, IOptions<NotificationOptions> mail, IOptions<ApplicationOptions> app, ILogger<JobEndpoints> logger)
{
    private const string Source = "SOURCE", Destination = "DESTINATION", Sql = "SQL", Api = "API", Smtp = "SMTP", FileKind = "FILE";
    private const int Rows = 5;
    private const string MailQueue = "EXEC CREATE_MAIL_TASK @NCM_ACTION, @NCM_DOCUMENT_NO, @NCM_RECIPIENT_MAIL, @NCM_MAIL_TOCCBCC, @NCM_MAIL_SUBJECT, @NCM_MAIL_BODY, @NCM_SENT_FLAG, @NCM_MEDIA";

    internal const string OldSessionsSql = "DELETE FROM NFA_REFRESH_TOKEN WHERE NRT_EXPIRES_UTC < DATEADD(DAY, -30, GETUTCDATE())";
    internal const string OldRunsSql = "DELETE FROM NFA_SCHEDULED_JOB_LOG WHERE NSL_RUN_AT < DATEADD(DAY, -90, GETDATE())";

    public async Task<IReadOnlyList<JobEndpointDto>> ListAsync(IReadOnlyList<string> tasks, CancellationToken ct)
    {
        var list = new List<JobEndpointDto>();
        foreach (var t in tasks.Distinct()) list.AddRange(await ForAsync(t, ct));
        return list;
    }

    private async Task<List<JobEndpointDto>> ForAsync(string task, CancellationToken ct)
    {
        var o = employee.Value;
        var m = mail.Value;
        var nfa = Nfa();
        var title = SchedulerTasks.Find(task)?.Title ?? task;
        JobEndpointDto E(string id, string role, string kind, string name, string system, string text, string note, bool test = false, bool used = true) => new(id, title, role, kind, name, system, text, note, used, test);
        var queue = E("mail-queue", Destination, Sql, "Alert mails are put into NFA_COMMUNICATION", nfa, MailQueue, "The Mail Dispatch job, or your present mail job, sends them.");
        switch (task)
        {
            case "EMPLOYEE_SYNC":
                var c = o.Columns;
                var my = Hr4u();
                var list = new List<JobEndpointDto>
                {
                    E("hr4u-changed", Source, Sql, "1. Changed employees", my, EmployeeMasterSource.ChangedSql(o.Table, c.UpdatedOn), $"@Days = {o.LookbackDays} (EmployeeMaster:LookbackDays). All employees are read with the first run after a start and every {o.FullReadHours} hours.", test: true),
                    E("hr4u-codes", Source, Sql, "2. All employee codes, to find employees that are missing in the copy", my, EmployeeMasterSource.CodesSql(o.Table, c.EmployeeCode), "Compared with the codes in " + o.MirrorTable + "."),
                    E("hr4u-missing", Source, Sql, "3. Missing employees", my, EmployeeMasterSource.ByCodesSql(o.Table, c.EmployeeCode, "@c0, @c1, …"), "In groups of 500 codes."),
                };
                var (address, request) = oracle.Describe();
                list.Add(address.Length == 0
                    ? E("oracle", Source, Api, "Oracle HCM employee report", "Not configured", string.Empty, "Section OracleReport of appsettings.json is empty. This job does not use it.", used: false)
                    : E("oracle", Source, Api, "Oracle HCM employee report", address, request, "This job does not use the API; it reads HR4U by SQL. You can test the API here.", test: true, used: false));
                string merge;
                try { merge = await mirror.MergeSqlAsync(ct); }
                catch (Exception ex) when (ex is DbException or InvalidOperationException) { logger.LogWarning(ex, "The columns of {Table} could not be read", o.MirrorTable); merge = string.Empty; }
                list.Add(E("mirror", Destination, Sql, "4. Copy in " + o.MirrorTable, nfa, merge.Length > 0 ? merge : $"MERGE {o.MirrorTable} … (the columns of the table could not be read)",
                    "#EMP_STAGE holds the active employees with an allowed e-mail domain, and leavers that are in the copy already. Only columns that exist in both tables are written."));
                if (o.UpdateUserMaster)
                {
                    list.Add(E("user-update", Destination, Sql, "5. Changed users in NFA_USER_MASTER", nfa, EmployeeUserSyncService.UpdateSql, "Only when a value is different. Lines and the own operating unit are saved in the same transaction."));
                    list.Add(E("user-insert", Destination, Sql, "6. New users in NFA_USER_MASTER", nfa, EmployeeUserSyncService.InsertSql, "The rules of the user type (Rules screen) apply at once; the entry for the own operating unit is saved in the same transaction."));
                    list.Add(E("error-file", Destination, FileKind, "7. Error file (CSV)", "Log folder of the application, HR4U", string.Empty, "Only when there are problems. Download it below the Run now button or in the run history."));
                }
                return list;
            case "HR4U_REPORT":
                return
                [
                    E("report-rows", Source, Sql, "Discrepancies of the last synchronisation", nfa, Hr4uDiscrepancyService.RowsSql, "Written by the HR4U Employee Sync job.", test: true),
                    E("report-rules", Source, Sql, "Recipients by rule", nfa, Hr4uDiscrepancyService.RuleRecipientsSql.Replace("@Admin", app.Value.AdminUserType.ToString(CultureInfo.InvariantCulture)),
                        "Users with Rule 12 (Unit MDM) get their operating units, users with Rule 13 (Universal MDM) all units (NHR_OU = 0). Administration, Rules.", test: true),
                    E("report-recipients", Source, Sql, "Further addresses", nfa, Hr4uDiscrepancyService.RecipientsSql, "Optional, for people who are not NFA users. Master Maintenance, HR4U Report Recipients. NHR_OU = 0: all operating units.", test: true),
                    E("report-smtp", Destination, Smtp, "Mail server", m.SmtpHost.Length == 0 ? "Not configured" : $"{m.SmtpHost}:{m.SmtpPort}{(m.EnableSsl ? " (TLS)" : "")}", $"From: {m.FromName} <{m.FromAddress}>",
                        !m.Enabled ? "Mails are switched off (Notifications:Enabled)." : m.RecipientOverride.IsDummy ? "Test mode: all mails go to " + string.Join(", ", m.RecipientOverride.To.Concat(m.RecipientOverride.Cc)) + "." : "One mail per operating unit, and one with all units for the universal MDM users. Excel file attached."),
                ];
            case "MAIL_DISPATCH":
                return
                [
                    E("mail-waiting", Source, Sql, "Waiting mails", nfa, MailDispatcher.WaitingSql, "The test shows the mails without their text.", test: true),
                    E("smtp", Destination, Smtp, "Mail server", m.SmtpHost.Length == 0 ? "Not configured" : $"{m.SmtpHost}:{m.SmtpPort}{(m.EnableSsl ? " (TLS)" : "")}", $"From: {m.FromName} <{m.FromAddress}>",
                        !m.Enabled ? "Mails are switched off (Notifications:Enabled)." : m.RecipientOverride.IsDummy ? "Test mode: all mails go to " + string.Join(", ", m.RecipientOverride.To.Concat(m.RecipientOverride.Cc)) + "." : "Mails go to the real recipients."),
                    E("mail-sent", Destination, Sql, "Mark as sent", nfa, MailDispatcher.SentSql("@Id0, @Id1, …"), "After each mail."),
                ];
            case "SEPARATION_ALERTS":
                return [E("separating", Source, Sql, "Approvers who leave within 7 days, with pending NFAs", nfa, SeparationService.SeparatingSql(o), "Approvers who have left already are listed on the Separation screen, but get no mail.", test: true), queue];
            case "STUCK_NFA_ALERTS":
                return [E("stuck", Source, Sql, "NFAs that are pending with an inactive approver", nfa, SeparationService.StuckSql, "The mail goes to the MDM contacts in NFA_MDM_MASTER.", test: true), queue];
            case "CLEAN_UP":
                return [E("sessions", Destination, Sql, "Expired sign-in sessions", nfa, OldSessionsSql, "Older than 30 days."), E("runs", Destination, Sql, "Old run history", nfa, OldRunsSql, "Older than 90 days.")];
            default: return [];
        }
    }

    public async Task<JobEndpointTestDto> TestAsync(CurrentUser by, IReadOnlyList<string> tasks, string id, CancellationToken ct)
    {
        var e = (await ListAsync(tasks, ct)).FirstOrDefault(x => x.Id == id && x.CanTest) ?? throw new NotFoundException("This entry cannot be tested.");
        logger.LogInformation("Scheduler: request {Endpoint} tested by {By}", id, by.UserId);
        var sw = Stopwatch.StartNew();
        JobEndpointTestDto Done(bool ok, string request, string response, List<string>? columns = null, IEnumerable<IReadOnlyList<string>>? rows = null, int? total = null) =>
            new(ok, request, response, (int)sw.ElapsedMilliseconds, columns ?? [], rows?.ToList() ?? [], total);
        try
        {
            switch (id)
            {
                case "hr4u-changed":
                    var (sql, total, found) = await hr4u.PreviewChangedAsync(employee.Value.LookbackDays, Rows, ct);
                    return Done(true, $"{sql}\n-- @Days = {employee.Value.LookbackDays}", Count(total, found.Count), ["Employee code", "Name", "E-mail", "Business", "Unit", "Department", "Designation", "Updated on"],
                        found.Select(r => Cells(r.EmployeeCode, r.Name, r.Email, r.Business, r.OperatingUnit, r.Department, r.Designation, r.SourceUpdatedOn)), total);
                case "oracle":
                    var (ok, response, employees) = await oracle.TestAsync(ct);
                    // Date of birth and mobile number are left out.
                    return Done(ok, e.Text, response, ["Employee code", "Name", "E-mail", "Status", "Business unit", "OU", "Department", "Last working day"],
                        employees.Take(Rows).Select(x => Cells(x.EmpCode, x.EmpName, x.WorkEmail, x.Status, x.BusinessUnitName, x.Ou, x.Department, x.Lwd)), ok ? employees.Count : null);
                default:
                    string[] columns = [];
                    var data = await db.QueryAsync(e.Text, r =>
                    {
                        // The text of a mail is not shown.
                        if (columns.Length == 0) columns = Enumerable.Range(0, r.FieldCount).Select(r.GetName).Where(n => !n.Equals("NCM_MAIL_BODY", StringComparison.OrdinalIgnoreCase)).ToArray();
                        return Cells(columns.Select(n => r[n]).ToArray());
                    }, ct: ct);
                    return Done(true, e.Text, Count(data.Count, Math.Min(data.Count, Rows)), [.. columns], data.Take(Rows), data.Count);
            }
        }
        catch (Exception ex) when (ex is DbException or HttpRequestException or InvalidOperationException or AppException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Scheduler: the test of {Endpoint} failed", id);
            return Done(false, e.Text, ex is OperationCanceledException ? "No answer within the time limit." : ex.Message);
        }
    }

    private static string Count(int total, int shown) => total == 0 ? "OK, no rows." : $"OK, {total:N0} row(s). The first {shown} are shown.";

    private static IReadOnlyList<string> Cells(params object?[] values) => values.Select(v => v switch
    {
        null or DBNull => string.Empty,
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() is { } s && s.Length > 200 ? s[..200] + "…" : Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty,
    }).ToList();

    private string Nfa()
    {
        using var cn = factory.Create();
        return $"SQL Server {cn.DataSource}, database {cn.Database}";
    }

    private string Hr4u()
    {
        var cs = configuration.GetConnectionString(employee.Value.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(cs)) return $"Not configured (connection string {employee.Value.ConnectionStringName})";
        try { var b = new MySqlConnectionStringBuilder(cs); return $"MySQL {b.Server}, database {b.Database}"; }
        catch (ArgumentException) { return $"Connection string {employee.Value.ConnectionStringName} is not valid"; }
    }
}
