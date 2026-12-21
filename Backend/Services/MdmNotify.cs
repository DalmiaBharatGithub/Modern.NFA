using NFA.Api.Data;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>
/// Routes an alert to the MDM teams listed in NFA_MDM_MASTER when an NFA cannot proceed because an
/// approver has been separated / de-activated (NFA_USER_MASTER.NUM_USER_ACTIVE = 0):
///   - plant MDM  : NMM_TYPE = 0 AND NMM_OU = the document's operating unit
///   - central MDM: NMM_TYPE = 1 (NMM_OU = 0)
/// Mail goes through the standard queue-only notification path using the "MDM SEPARATION ALERT" template.
/// Returns the number of recipients the alert was queued to (0 = no active MDM recipient configured).
/// </summary>
internal static class MdmNotify
{
    public static async Task<int> AlertAsync(IDbExecutor db, INotificationService notify,
        string refNo, long ou, string approverName, string level, string reason, CancellationToken ct)
    {
        var rows = await db.QueryAsync(
            "SELECT NMM_EMAIL, NMM_TYPE FROM NFA_MDM_MASTER " +
            "WHERE ISNULL(NMM_ACTIVE, 0) = 1 AND CHARINDEX('@', ISNULL(NMM_EMAIL, '')) > 0 " +
            "AND ((NMM_TYPE = 0 AND NMM_OU = @Ou) OR NMM_TYPE = 1)",
            r => (Mail: r.Str("NMM_EMAIL"), Type: r.Int("NMM_TYPE")), new { Ou = ou }, ct: ct);
        if (rows.Count == 0) return 0;

        var to = rows
            .Select(x => (Name: x.Type == 1 ? "Central MDM Team" : "Plant MDM Team", Mail: x.Mail))
            .ToList();
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DocumentNo"] = refNo,
            ["OU"] = ou.ToString(),
            ["ApproverName"] = approverName ?? string.Empty,
            ["Level"] = level ?? string.Empty,
            ["Reason"] = reason ?? string.Empty,
        };
        await notify.QueueDirectAsync("MDM SEPARATION ALERT", refNo, to, [], tokens, ct);
        return to.Count;
    }
}
