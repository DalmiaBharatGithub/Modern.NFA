using System.Data;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>
/// Legacy mailClass.createTask: recipients from NFA_MAIL_TEMPLATES (NMT_RECEIPENT_TO / _CC), body placeholders replaced,
/// one row per recipient queued through the CREATE_MAIL_TASK procedure (NFA_COMMUNICATION, NCM_SENT_FLAG = 0).
/// Mail failures never fail the business transaction (same as legacy).
/// </summary>
public sealed class NotificationService(IDbExecutor db, IOptions<NotificationOptions> options, IOptions<ApplicationOptions> app,
    ILogger<NotificationService> logger) : INotificationService
{
    private static readonly Dictionary<string, string> RecipientSql = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CREATOR"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_APPROVER_LEVEL = 0 AND B.NFA_DOCUMENT_NO = @Doc",
        ["NEXT APPROVER"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG = 1 AND B.NFA_DOCUMENT_NO = @Doc",
        ["CREATOR AND APPROVERS"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG = 2 AND B.NFA_DOCUMENT_NO = @Doc",
        ["APPROVERS"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG > 0 AND B.NFA_DOCUMENT_NO = @Doc",
        ["CREATOR AND APPROVERS AND RETURN USER"] =
            "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG = 2 AND B.NFA_DOCUMENT_NO = @Doc " +
            "UNION ALL SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME), A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_ACTION_APPROVERS C WHERE A.NUM_USER_ID = C.NAA_USER_ID AND C.NAA_ACTIVE = 0 AND C.NAA_ACTION = 'RETURN TO APPROVER' AND C.NAA_DOCUMENT_NO = @Doc",
        ["RETURN TO APPROVER"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_FOR_APPROVAL B WHERE A.NUM_USER_ID = B.NFA_APPROVER_ID AND B.NFA_ACTION_FLAG = 1 AND B.NFA_DOCUMENT_NO = @Doc",
        ["INITIATOR"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_ACTION_APPROVERS C WHERE A.NUM_USER_ID = C.NAA_USER_ID AND C.NAA_ACTIVE = 2 AND C.NAA_ACTION = 'INITIATOR' AND C.NAA_DOCUMENT_NO = @Doc",
        ["PEER PERSONS"] = "SELECT DISTINCT dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_PEER_REVIEW C WHERE A.NUM_USER_ID = C.NPR_REVIEWER_ID AND C.NPR_TASK_STATUS IN (0,1) AND C.NPR_DOCUMENT_NO = @Doc AND C.NPR_QEST_ID = (SELECT MAX(X.NPR_QEST_ID) FROM NFA_PEER_REVIEW X WHERE X.NPR_DOCUMENT_NO = C.NPR_DOCUMENT_NO)",
        ["PEER INITIATOR"] = "SELECT TOP(1) dbo.CamelCase(A.NUM_USER_NAME) NUM_USER_NAME, A.NUM_USER_MAIL FROM NFA_USER_MASTER A, NFA_PEER_REVIEW C WHERE A.NUM_USER_ID = C.NPR_INITIATOR_ID AND C.NPR_TASK_STATUS IN (0,1) AND C.NPR_DOCUMENT_NO = @Doc AND C.NPR_QEST_ID = (SELECT MAX(X.NPR_QEST_ID) FROM NFA_PEER_REVIEW X WHERE X.NPR_DOCUMENT_NO = C.NPR_DOCUMENT_NO)",
    };

    public async Task QueueAsync(string action, string documentNo, MailContext c, CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        try
        {
            var template = await db.QueryFirstOrDefaultAsync(
                "SELECT TOP(1) NMT_RECEIPENT_TO, NMT_RECEIPENT_CC, NMT_MAIL_BODY FROM NFA_MAIL_TEMPLATES WHERE NMT_ACTION = @Action",
                r => (To: r.Str("NMT_RECEIPENT_TO"), Cc: r.Str("NMT_RECEIPENT_CC"), Body: r.Str("NMT_MAIL_BODY")), new { Action = action }, ct: ct);
            if (template.Body is null)
            {
                logger.LogWarning("Mail template {Action} not found – no mail queued for {Doc}", action, documentNo);
                return;
            }
            var to = await RecipientsAsync(template.To, documentNo, ct);
            var cc = await RecipientsAsync(template.Cc, documentNo, ct);
            if (to.Count == 0) return;

            var greeting = to.Count > 1 ? "Dear All" : to[0].Name;
            var body = Fill(template.Body, greeting, documentNo, c);
            var subject = $"noReply@NFA [{documentNo}]";
            foreach (var r in to) await QueueOneAsync(action, documentNo, r.Mail, "TO", subject, body, ct);
            foreach (var r in cc) await QueueOneAsync(action, documentNo, r.Mail, "CC", subject, body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Queuing mail {Action} for {Doc} failed", action, documentNo);
        }
    }

    public async Task QueueDirectAsync(string action, string refNo, IReadOnlyList<(string Name, string Mail)> to,
        IReadOnlyList<(string Name, string Mail)> cc, IReadOnlyDictionary<string, string> tokens, CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        try
        {
            var body0 = await db.QueryFirstOrDefaultAsync(
                "SELECT TOP(1) NMT_MAIL_BODY FROM NFA_MAIL_TEMPLATES WHERE NMT_ACTION = @Action",
                r => r.Str("NMT_MAIL_BODY"), new { Action = action }, ct: ct);
            if (string.IsNullOrWhiteSpace(body0))
            {
                logger.LogWarning("Mail template {Action} not found – no mail queued for {Ref}", action, refNo);
                return;
            }
            var cleanTo = to.Where(r => r.Mail.Contains('@')).DistinctBy(r => r.Mail.ToLowerInvariant()).ToList();
            var cleanCc = cc.Where(r => r.Mail.Contains('@')).DistinctBy(r => r.Mail.ToLowerInvariant()).ToList();
            if (cleanTo.Count == 0 && cleanCc.Count == 0) return;

            var subject = $"noReply@NFA [{refNo}]";
            foreach (var r in cleanTo) await QueueOneAsync(action, refNo, r.Mail, "TO", subject, FillTokens(body0, r.Name, tokens), ct);
            foreach (var r in cleanCc) await QueueOneAsync(action, refNo, r.Mail, "CC", subject, FillTokens(body0, r.Name, tokens), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Queuing direct mail {Action} for {Ref} failed", action, refNo);
        }
    }

    private string FillTokens(string template, string recipient, IReadOnlyDictionary<string, string> tokens)
    {
        var name = System.Net.WebUtility.HtmlEncode(recipient);
        var body = template.Replace("{Recipient}", name).Replace("#Receipent#", name).Replace("{URL}", app.Value.SiteAddress);
        // PendingList is a list built by SeparationService (its items are encoded there); every other value is text.
        foreach (var kv in tokens) body = body.Replace("{" + kv.Key + "}", kv.Key == "PendingList" ? kv.Value : System.Net.WebUtility.HtmlEncode(kv.Value ?? string.Empty));
        return body;
    }

    public async Task<MailContext> BuildContextAsync(string documentNo, string loginUser, CancellationToken ct)
    {
        var approvers = await db.QueryAsync(
            "SELECT dbo.CamelCase(B.NUM_USER_NAME) NM FROM NFA_FOR_APPROVAL A, NFA_USER_MASTER B WHERE A.NFA_APPROVER_ID = B.NUM_USER_ID " +
            "AND A.NFA_ACTION_FLAG > 1 AND A.NFA_DOCUMENT_NO = @Doc ORDER BY A.NFA_APPROVER_LEVEL", r => r.Str("NM"), new { Doc = documentNo }, ct: ct);
        var ctx = await db.QueryFirstOrDefaultAsync(
            "SELECT A.NDM_PROPOSAL_TEXT, A.NDM_CR_LOGIN, CONVERT(VARCHAR(10), A.NDM_CR_DATE, 105) NDM_CR_DATE, CONVERT(VARCHAR(10), B.NFA_ACTION_DATE, 105) NFA_ACTION_DATE, " +
            "(SELECT TOP(1) NDS_DESCRIPTION FROM NFA_DOCUMENT_STATUS WHERE NDS_ID = (SELECT MAX(NFA_ACTION_FLAG) FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO)) STATUS " +
            "FROM NFA_DOCUMENT_MASTER A LEFT OUTER JOIN (SELECT NFA_DOCUMENT_NO, NFA_ACTION_DATE FROM NFA_FOR_APPROVAL WHERE NFA_ACTION_FLAG = 9) B ON (A.NDM_DOCUMENT_NO = B.NFA_DOCUMENT_NO) " +
            "WHERE A.NDM_DOCUMENT_NO = @Doc",
            r => new MailContext(r.Text("NDM_PROPOSAL_TEXT"), r.Str("NDM_CR_DATE"), r.Str("STATUS"), r.Str("NDM_CR_LOGIN"),
                string.Join(", ", approvers), r.Str("NFA_ACTION_DATE"), LoginUser: loginUser),
            new { Doc = documentNo }, ct: ct);
        return ctx ?? new MailContext(LoginUser: loginUser);
    }

    private async Task<List<(string Name, string Mail)>> RecipientsAsync(string type, string documentNo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(type) || !RecipientSql.TryGetValue(type.Trim(), out var sql)) return [];
        var rows = await db.QueryAsync(sql, r => (Name: r.Str("NUM_USER_NAME"), Mail: r.Str("NUM_USER_MAIL")), new { Doc = documentNo }, ct: ct);
        return rows.Where(r => r.Mail.Contains('@')).DistinctBy(r => r.Mail.ToLowerInvariant()).ToList();
    }

    private Task QueueOneAsync(string action, string documentNo, string recipient, string toCc, string subject, string body, CancellationToken ct) =>
        db.ExecuteAsync("CREATE_MAIL_TASK", new DbParams()
            .Add("NCM_ACTION", action).Add("NCM_DOCUMENT_NO", documentNo).Add("NCM_RECIPIENT_MAIL", recipient)
            .Add("NCM_MAIL_TOCCBCC", toCc).Add("NCM_MAIL_SUBJECT", subject).Add("NCM_MAIL_BODY", body, DbType.AnsiString, -1)
            .Add("NCM_SENT_FLAG", 0).Add("NCM_MEDIA", "Office365"), CommandType.StoredProcedure, ct);

    /// <summary>The template is HTML written by an administrator; every value put into it is text from users and is encoded.</summary>
    private string Fill(string template, string receipent, string nfa, MailContext c) => template
        .Replace("#Receipent#", E(receipent)).Replace("#NFA#", E(nfa)).Replace("#Proposal_Text#", E(c.ProposalText))
        .Replace("#Date#", E(c.NfaDate)).Replace("#Status#", E(c.Status)).Replace("#Creator#", E(Camel(c.Creator)))
        .Replace("#All_Previous_Approver#", E(c.PreviousApprovers)).Replace("#APRDate#", E(c.ApproveDate))
        .Replace("#Comments#", E(c.UserComments)).Replace("#RRReply#", E(c.ReturnReply)).Replace("#Peer_Comments#", E(c.PeerComments))
        .Replace("#Returned_User#", E(c.LoginUser)).Replace("#Peer_User#", E(c.LoginUser)).Replace("#URL#", app.Value.SiteAddress);

    public static string E(string? value) => PlainText.ToHtml(value);

    private static string Camel(string s) =>
        string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 1 ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant() : w.ToUpperInvariant()));

    public async Task<IReadOnlyList<MailCommunicationDto>> CommunicationsAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT NCM_CODE, ISNULL(NCM_ACTION,'') NCM_ACTION, ISNULL(NCM_RECIPIENT_MAIL,'') NCM_RECIPIENT_MAIL, ISNULL(NCM_MAIL_TOCCBCC,'') NCM_MAIL_TOCCBCC, " +
            "ISNULL(NCM_MAIL_SUBJECT,'') NCM_MAIL_SUBJECT, ISNULL(NCM_MAIL_BODY,'') NCM_MAIL_BODY, ISNULL(NCM_MEDIA,'') NCM_MEDIA, ISNULL(NCM_SENT_FLAG,0) NCM_SENT_FLAG " +
            "FROM NFA_COMMUNICATION WHERE NCM_DOCUMENT_NO = @Doc ORDER BY NCM_CODE DESC",
            r => new MailCommunicationDto(r.Long("NCM_CODE"), r.Str("NCM_ACTION"), r.Str("NCM_RECIPIENT_MAIL"), r.Str("NCM_MAIL_TOCCBCC"),
                r.Str("NCM_MAIL_SUBJECT"), r.Text("NCM_MAIL_BODY"), r.Str("NCM_MEDIA"), r.Int("NCM_SENT_FLAG") == 1),
            new { Doc = documentNo }, ct: ct);
}

/// <summary>
/// Sends queued NFA_COMMUNICATION rows over SMTP (replaces eMail.process_email_O365) and sets NCM_SENT_FLAG = 1.
/// Started by the built-in job "Mail Dispatch" of the scheduler. Notifications:DispatchEnabled is only the first setting of that job.
/// </summary>
public sealed class MailDispatcher(IDbExecutor db, IOptions<NotificationOptions> options, ILogger<MailDispatcher> logger)
{
    // Also shown on the Scheduler screen.
    internal const string WaitingSql =
        "SELECT TOP(200) NCM_CODE, NCM_DOCUMENT_NO, NCM_RECIPIENT_MAIL, NCM_MAIL_TOCCBCC, NCM_MAIL_SUBJECT, NCM_MAIL_BODY FROM NFA_COMMUNICATION WHERE NCM_SENT_FLAG = 0 ORDER BY NCM_CODE";
    internal static string SentSql(string codes) => $"UPDATE NFA_COMMUNICATION SET NCM_SENT_FLAG = 1 WHERE NCM_CODE IN ({codes})";

    /// <summary>A line break in a mail header would start a new header.</summary>
    public static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>Recipients of a mail. In DEV / QA only the configured test addresses; the real recipients are ignored.</summary>
    internal static void Address(MailMessage msg, NotificationOptions o, IEnumerable<string> to)
    {
        static void Add(MailAddressCollection list, IEnumerable<string> addresses) { foreach (var a in addresses) if (MailAddress.TryCreate(a.Trim(), out var ad)) list.Add(ad); }
        Add(msg.To, o.RecipientOverride.IsDummy ? o.RecipientOverride.To : to);
        if (o.RecipientOverride.IsDummy) Add(msg.CC, o.RecipientOverride.Cc);
    }

    /// <returns>Result text for the scheduler.</returns>
    public async Task<string> DispatchAsync(CancellationToken ct)
    {
        var opt = options.Value;
        if (!opt.Enabled) return "Mails are switched off (Notifications:Enabled).";
        if (string.IsNullOrWhiteSpace(opt.SmtpHost)) throw new BusinessRuleException("No mail server is set (Notifications:SmtpHost).");
        JobProgress.Step(SchedulerTasks.ReadMails);
        var rows = await db.QueryAsync(
            WaitingSql,
            r => (Code: r.Long("NCM_CODE"), Doc: r.Str("NCM_DOCUMENT_NO"), Mail: r.Str("NCM_RECIPIENT_MAIL"), Kind: r.Str("NCM_MAIL_TOCCBCC"),
                  Subject: r.Str("NCM_MAIL_SUBJECT"), Body: r.Text("NCM_MAIL_BODY")), ct: ct);
        if (rows.Count == 0) return SchedulerTasks.NothingToSend;
        JobProgress.Step(SchedulerTasks.SendMails);
        int sent = 0, handled = 0;

        var ovr = opt.RecipientOverride;
        using var smtp = new SmtpClient(opt.SmtpHost, opt.SmtpPort) { EnableSsl = opt.EnableSsl };
        foreach (var group in rows.GroupBy(r => (r.Doc, r.Subject, r.Body)))
        {
            JobProgress.Count(handled, rows.Count);
            handled += group.Count();
            using var msg = new MailMessage { From = new MailAddress(opt.FromAddress, opt.FromName), Subject = OneLine(group.Key.Subject), Body = group.Key.Body, IsBodyHtml = true };
            if (ovr.IsDummy) Address(msg, opt, []);
            else
            {
                foreach (var r in group)
                {
                    if (!MailAddress.TryCreate(r.Mail, out var addr)) continue;
                    if (r.Kind.Equals("CC", StringComparison.OrdinalIgnoreCase)) msg.CC.Add(addr); else msg.To.Add(addr);
                }
            }
            if (msg.To.Count == 0 && msg.CC.Count == 0)
            {
                JobProgress.Problem(group.Key.Doc, $"Not sent, no valid recipient address: {string.Join("; ", group.Select(g => g.Mail))}");
                // Dummy mode with no inbox configured, or no valid addresses — mark done so the row is not retried forever.
                var pSkip = new DbParams();
                var idsSkip = pSkip.AddList("Id", group.Select(g => g.Code));
                await db.ExecuteAsync(SentSql(idsSkip), pSkip, ct: ct);
                continue;
            }
            try { await smtp.SendMailAsync(msg, ct); }
            catch (SmtpException ex) { JobProgress.Problem(group.Key.Doc, $"The mail could not be sent: {ex.Message}"); throw; }
            var p = new DbParams();
            var ids = p.AddList("Id", group.Select(g => g.Code));
            await db.ExecuteAsync(SentSql(ids), p, ct: ct);
            logger.LogInformation("Mail for {Doc} sent to {Count} recipient(s)", group.Key.Doc, msg.To.Count + msg.CC.Count);
            sent++;
        }
        return $"{sent} mail(s) sent.";
    }
}
