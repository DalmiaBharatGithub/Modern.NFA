using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Scheduler;

/// <summary>
/// Mail to every active ADMIN user and Super User when a job has failed. It is sent at once and directly, because the queue needs the Mail Dispatch job.
/// A job that keeps failing for the same reason is reported once per hour (Mail Dispatch runs every minute); another reason, or a failure after a good run, at once.
/// </summary>
public sealed class JobFailureMail(IOptions<NotificationOptions> mail, IOptions<ApplicationOptions> app, IHostEnvironment env, TimeProvider clock, ILogger<JobFailureMail> logger)
{
    private static readonly TimeSpan Repeat = TimeSpan.FromHours(1);
    internal const string AdminsSql = "SELECT DISTINCT NUM_USER_MAIL FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 AND NUM_USER_MAIL LIKE '%@%' AND (NUM_SUPER_USER = 1 OR TRY_CONVERT(int, NUM_USER_TYPE) = @Admin)";

    private sealed record Last(string Reason, DateTimeOffset Sent, int Since);
    private readonly ConcurrentDictionary<long, Last> _last = new();

    public void Succeeded(long jobId) => _last.TryRemove(jobId, out _);

    /// <summary>Never throws: a mail problem must not change the result of the job.</summary>
    /// <returns>Addresses the mail was sent to; 0 = no mail.</returns>
    public async Task<int> SendAsync(IDbExecutor db, long jobId, string job, string startedBy, string detail, IReadOnlyList<JobProblem> problems, CancellationToken ct)
    {
        try
        {
            var o = mail.Value;
            if (!o.Enabled || string.IsNullOrWhiteSpace(o.SmtpHost)) { logger.LogWarning("Job {Name} failed; no mail to the administrators, because mails are switched off or no mail server is set", job); return 0; }
            var now = clock.GetUtcNow();
            // The number of mails or the time in the text may change; the problem itself is compared.
            var reason = problems.Count > 0 ? string.Join('|', problems.Select(p => p.Problem).Distinct()) : detail;
            var before = _last.GetValueOrDefault(jobId);
            if (before is not null && before.Reason == reason && now - before.Sent < Repeat) { _last[jobId] = before with { Since = before.Since + 1 }; return 0; }

            var admins = await db.QueryAsync(AdminsSql, r => r.Str("NUM_USER_MAIL").Trim(), new { Admin = app.Value.AdminUserType }, ct: ct);
            using var msg = Message(o, job, startedBy, env.EnvironmentName, detail, problems, clock.GetLocalNow().DateTime, before?.Reason == reason ? before.Since : 0);
            MailDispatcher.Address(msg, o, admins.Distinct(StringComparer.OrdinalIgnoreCase));
            var count = msg.To.Count + msg.CC.Count;
            if (count == 0) { logger.LogWarning("Job {Name} failed; no administrator has a valid e-mail address", job); return 0; }
            using var smtp = new SmtpClient(o.SmtpHost, o.SmtpPort) { EnableSsl = o.EnableSsl, Timeout = 30_000 };
            await smtp.SendMailAsync(msg, ct);
            _last[jobId] = new Last(reason, now, 0);
            logger.LogInformation("Failure of job {Name} reported to {Count} administrator address(es)", job, count);
            return count;
        }
        catch (Exception ex) { logger.LogError(ex, "The failure of job {Name} could not be reported by mail", job); return 0; }
    }

    internal static MailMessage Message(NotificationOptions o, string job, string startedBy, string environment, string detail, IReadOnlyList<JobProblem> problems, DateTime at, int skipped)
    {
        static string H(string s) => WebUtility.HtmlEncode(s);
        static string Row(string k, string v) => $"<tr><td style=\"border:1px solid #bfc9da;padding:4px 10px;background:#eef2f8\"><b>{k}</b></td><td style=\"border:1px solid #bfc9da;padding:4px 10px\">{v}</td></tr>";
        var reasons = problems.Select(p => p.Item.Length > 0 ? $"{p.Item}: {p.Problem}" : p.Problem).Distinct().ToList();
        var list = reasons.Count == 0 ? H(detail).Replace("\n", "<br>") : string.Concat(reasons.Take(20).Select(r => $"<div>{H(r)}</div>")) + (reasons.Count > 20 ? $"<div>and {reasons.Count - 20} more</div>" : string.Empty);
        return new MailMessage
        {
            From = new MailAddress(o.FromAddress, o.FromName), IsBodyHtml = true,
            Subject = MailDispatcher.OneLine($"NFA {environment}: job '{job}' failed"),
            Body = "<div style=\"font-family:Calibri,Arial,sans-serif;font-size:14px\"><p>Dear administrator,</p>" + $"<p>The scheduled job <b>{H(job)}</b> has failed.</p><table style=\"border-collapse:collapse;font-size:13px\">" +
                Row("Environment", H(environment)) + Row("Time", at.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture)) + Row("Started by", H(startedBy)) + Row("Reason", list) +
                (skipped > 0 ? Row("Since the last mail", $"{skipped} more failure(s) for the same reason") : string.Empty) + "</table>" +
                "<p>Details: Administration → Scheduler, history of the job. The same failure is reported again after one hour at the earliest.</p>" +
                "<p style=\"color:#666;font-size:12px\">This is an automatic mail of the Note For Approval application.</p></div>",
        };
    }
}
