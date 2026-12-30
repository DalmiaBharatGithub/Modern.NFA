using System.Collections.Concurrent;
using System.Threading.Channels;
using NFA.Api.Data;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>
/// Real-time notifications. The browser keeps one connection open (GET /api/notifications/stream). While somebody is connected, this service looks for
/// new rows in NFA_WORKFLOW_AUDIT every two seconds – one small query for the whole API – and wakes the users who take part in these NFAs. The row can come from any
/// server or application that writes the audit. The signal has no content: the browser then reads its own notifications.
/// </summary>
public sealed class NotificationStream(IServiceScopeFactory scopes, ILogger<NotificationStream> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private readonly ConcurrentDictionary<Guid, (long UserId, Channel<bool> Signal)> _clients = new();

    public sealed class Subscription(NotificationStream owner, Guid id, ChannelReader<bool> signals) : IDisposable
    {
        public ChannelReader<bool> Signals { get; } = signals;
        public void Dispose() => owner._clients.TryRemove(id, out _);
    }

    public Subscription Subscribe(long userId)
    {
        // One waiting signal is enough: the browser reads everything that is new.
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        var id = Guid.NewGuid();
        _clients[id] = (userId, channel);
        return new Subscription(this, id, channel.Reader);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        long? last = null;
        var failed = false;
        using var timer = new PeriodicTimer(Interval);
        while (true)
        {
            try { if (!await timer.WaitForNextTickAsync(ct)) return; } catch (OperationCanceledException) { return; }
            if (_clients.IsEmpty) { last = null; continue; }
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IDbExecutor>();
                var max = Convert.ToInt64(await db.ExecuteScalarAsync("SELECT ISNULL(MAX(NWA_CODE), 0) FROM NFA_WORKFLOW_AUDIT", ct: ct) ?? 0L);
                if (last is { } from && max > from)
                {
                    var users = await UsersAsync(db, from, max, ct);
                    foreach (var c in _clients.Values.Where(c => users.Contains(c.UserId))) c.Signal.Writer.TryWrite(true);
                }
                last = max;
                failed = false;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (!failed) logger.LogError(ex, "Real-time notifications: NFA_WORKFLOW_AUDIT could not be read; trying again");   // once, not every two seconds
                failed = true;
            }
        }
    }

    /// <summary>Creator, approvers and reviewers of the NFAs with new activities, and the old approver after a switch.</summary>
    public static async Task<HashSet<long>> UsersAsync(IDbSession db, long from, long to, CancellationToken ct) =>
        (await db.QueryAsync(
            "SELECT D.NDM_USER_ID UID FROM NFA_WORKFLOW_AUDIT W JOIN NFA_DOCUMENT_MASTER D ON D.NDM_DOCUMENT_NO = W.NWA_DOCUMENT_NO WHERE W.NWA_CODE > @From AND W.NWA_CODE <= @To " +
            "UNION SELECT F.NFA_APPROVER_ID FROM NFA_WORKFLOW_AUDIT W JOIN NFA_FOR_APPROVAL F ON F.NFA_DOCUMENT_NO = W.NWA_DOCUMENT_NO WHERE W.NWA_CODE > @From AND W.NWA_CODE <= @To " +
            "UNION SELECT P.NPR_REVIEWER_ID FROM NFA_WORKFLOW_AUDIT W JOIN NFA_PEER_REVIEW P ON P.NPR_DOCUMENT_NO = W.NWA_DOCUMENT_NO WHERE W.NWA_CODE > @From AND W.NWA_CODE <= @To " +
            "UNION SELECT W.NWA_FROM_USER FROM NFA_WORKFLOW_AUDIT W WHERE W.NWA_FROM_USER IS NOT NULL AND W.NWA_CODE > @From AND W.NWA_CODE <= @To",
            r => r.Long("UID"), new { From = from, To = to }, ct: ct)).ToHashSet();
}
