using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Approvers about to separate: NFA_USER_MASTER joined (by e-mail) to employee_master.last_working_date,
/// limited to those who still have documents pending with them in NFA_FOR_APPROVAL. Drives the Separation
/// menu/page and the "SEPARATION OF APPROVER" mail (sent in the 7 days before the last working day).
/// </summary>
public sealed class SeparationService(IDbExecutor db, INotificationService notify,
    IOptions<EmployeeMasterOptions> emp, ILogger<SeparationService> logger) : ISeparationService
{
    // A level still awaiting this approver's action (0 = not yet reached, 1 = pending with them).
    private const string PendingPredicate =
        "F.NFA_APPROVER_ID = U.NUM_USER_ID AND F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG IN (0, 1)";

    private static string Q(string identifier)
    {
        foreach (var ch in identifier)
            if (!char.IsLetterOrDigit(ch) && ch != '_') throw new InvalidOperationException($"Invalid column/table name: {identifier}");
        return "[" + identifier + "]";
    }

    public async Task<IReadOnlyList<SeparatingApproverDto>> ListAsync(CancellationToken ct)
    {
        var o = emp.Value;
        var tbl = o.MirrorTable;                       // e.g. dbo.employee_master (trusted config)
        var mail = Q(o.Columns.Email);
        var lwd = Q(o.Columns.LastWorkingDate);

        var people = await db.QueryAsync(
            "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, dbo.CamelCase(U.NUM_USER_NAME) NM, U.NUM_USER_MAIL, " +
            "CONVERT(varchar(10), E.LWD, 105) LWD, DATEDIFF(day, CAST(GETDATE() AS date), CAST(E.LWD AS date)) DAYS_LEFT, " +
            $"(SELECT COUNT(*) FROM NFA_FOR_APPROVAL F WHERE {PendingPredicate}) PENDING " +
            "FROM NFA_USER_MASTER U " +
            $"JOIN (SELECT {mail} MAIL, MIN({lwd}) LWD FROM {tbl} WHERE {lwd} IS NOT NULL GROUP BY {mail}) E " +
            "ON LTRIM(RTRIM(E.MAIL)) = LTRIM(RTRIM(U.NUM_USER_MAIL)) AND LEN(LTRIM(RTRIM(E.MAIL))) > 0 " +
            "WHERE CAST(E.LWD AS date) <= DATEADD(day, 7, CAST(GETDATE() AS date)) " +
            $"AND EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE {PendingPredicate}) " +
            "ORDER BY E.LWD",
            r => (Id: r.Long("NUM_USER_ID"), Code: r.Long("NUM_USER_CODE"), Name: r.Str("NM"), Mail: r.Str("NUM_USER_MAIL"),
                  Lwd: r.Str("LWD"), Days: r.Int("DAYS_LEFT"), Pending: r.Int("PENDING")), ct: ct);
        if (people.Count == 0) return [];

        var p = new DbParams();
        var inClause = p.AddList("Uid", people.Select(x => x.Id));
        var docs = await db.QueryAsync(
            "SELECT F.NFA_APPROVER_ID UID, F.NFA_DOCUMENT_NO DOC FROM NFA_FOR_APPROVAL F " +
            $"WHERE F.NFA_APPROVER_ID IN ({inClause}) AND F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG IN (0, 1) " +
            "ORDER BY F.NFA_DOCUMENT_NO",
            r => (Uid: r.Long("UID"), Doc: r.Str("DOC")), p, ct: ct);
        var byUser = docs.GroupBy(d => d.Uid).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Doc).Distinct().ToList());

        return people.Select(x => new SeparatingApproverDto(x.Id, x.Code, x.Name, x.Mail, x.Lwd, x.Days, x.Days < 0,
            x.Pending, byUser.TryGetValue(x.Id, out var d) ? d : [])).ToList();
    }

    public async Task<int> NotifyAsync(CancellationToken ct)
    {
        var list = await ListAsync(ct);
        // Prior 7 days: upcoming separation within the next week (already-separated stays on the menu but is not re-mailed).
        var due = list.Where(x => x.DaysLeft is >= 0 and <= 7 && x.PendingCount > 0).ToList();
        foreach (var a in due)
        {
            var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ApproverName"] = a.Name,
                ["ApproverMail"] = a.Mail,
                ["LastWorkingDate"] = a.LastWorkingDate,
                ["PendingCount"] = a.PendingCount.ToString(),
                ["PendingList"] = a.PendingDocs.Count == 0 ? string.Empty
                    : "<ul>" + string.Concat(a.PendingDocs.Select(d => $"<li>{d}</li>")) + "</ul>",
            };
            await notify.QueueDirectAsync("SEPARATION OF APPROVER", $"SEP-{a.UserCode}",
                [(a.Name, a.Mail)], [], tokens, ct);
        }
        if (due.Count > 0) logger.LogInformation("Separation notices queued for {Count} approver(s)", due.Count);
        return due.Count;
    }

    /// <summary>
    /// Documents that can no longer move because the approver currently holding them (NFA_ACTION_FLAG = 1)
    /// has been de-activated (NUM_USER_ACTIVE = 0). Each one alerts the plant MDM (by the document's OU) and
    /// the central MDM team via NFA_MDM_MASTER. Used by the on-demand endpoint and the daily background cycle.
    /// </summary>
    public async Task<int> NotifyStuckByInactiveApproverAsync(CancellationToken ct)
    {
        var stuck = await db.QueryAsync(
            "SELECT F.NFA_DOCUMENT_NO DOC, F.NFA_APPROVER_LEVEL LVL, LTRIM(RTRIM(U.NUM_USER_NAME)) NM, ISNULL(M.NDM_OU, 0) OU " +
            "FROM NFA_FOR_APPROVAL F " +
            "JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = F.NFA_APPROVER_ID " +
            "JOIN NFA_DOCUMENT_MASTER M ON M.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO " +
            "WHERE F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG = 1 AND ISNULL(U.NUM_USER_ACTIVE, 0) <> 1 " +
            "ORDER BY F.NFA_DOCUMENT_NO",
            r => (Doc: r.Str("DOC"), Lvl: r.Int("LVL"), Nm: r.Str("NM"), Ou: r.Long("OU")), ct: ct);

        var alerted = 0;
        foreach (var d in stuck)
            if (await MdmNotify.AlertAsync(db, notify, d.Doc, d.Ou, d.Nm, $"L{d.Lvl}", "stuck at the current level (approver separated)", ct) > 0)
                alerted++;

        if (stuck.Count > 0) logger.LogInformation("MDM alerts queued for {Count} stuck document(s) (separated approver).", alerted);
        return alerted;
    }
}

/// <summary>Daily background job that queues separation notices (approvers separating within the next 7 days).</summary>
public sealed class SeparationNoticeService(IServiceScopeFactory scopes, IOptions<NotificationOptions> options,
    ILogger<SeparationNoticeService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        // First run shortly after startup, then once a day.
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<ISeparationService>();
                await svc.NotifyAsync(stoppingToken);
                await svc.NotifyStuckByInactiveApproverAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { logger.LogError(ex, "Separation notice cycle failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
