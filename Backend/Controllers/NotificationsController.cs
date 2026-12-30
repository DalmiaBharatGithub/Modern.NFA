using Microsoft.AspNetCore.Mvc;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services;

namespace NFA.Api.Controllers;

/// <summary>Requirement 5 — notification bell: recent activities for the signed-in user, with per-user read state.</summary>
[Route("api/notifications")]
public sealed class NotificationsController(INotificationFeedService notifications) : BaseApiController
{
    public const string StreamRoute = "stream", StreamPath = "/api/notifications/" + StreamRoute;

    /// <summary>Recent notifications. By default only the unread ones (Requirement 5.2).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<NotificationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Feed([FromQuery] int take = 30, [FromQuery] bool unreadOnly = true, CancellationToken ct = default) =>
        Envelope(await notifications.FeedAsync(CurrentUser, take, unreadOnly, ct));

    /// <summary>Unread notification count for the bell badge.</summary>
    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(ApiResponse<int>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) =>
        Envelope(await notifications.UnreadCountAsync(CurrentUser, ct));

    /// <summary>
    /// Real-time signal (server-sent events): "changed" when an NFA of the user has a new activity. Ends when the access token expires; the browser connects again.
    /// </summary>
    [HttpGet(StreamRoute)]
    [Produces("text/event-stream")]
    public async Task Stream([FromServices] NotificationStream stream, [FromServices] IHostApplicationLifetime app, CancellationToken aborted)
    {
        var left = long.TryParse(User.FindFirst("exp")?.Value, out var exp) ? DateTimeOffset.FromUnixTimeSeconds(exp) - DateTimeOffset.UtcNow : TimeSpan.FromMinutes(10);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted, app.ApplicationStopping);
        stop.CancelAfter(left > TimeSpan.FromSeconds(5) ? left : TimeSpan.FromSeconds(5));
        using var mine = stream.Subscribe(CurrentUser.UserId);
        HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        Response.Headers.ContentEncoding = "identity";   // keeps the dynamic compression of IIS from holding the events back
        try
        {
            await SendAsync("event: ready\ndata: 1\n\n");
            while (true)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                wait.CancelAfter(TimeSpan.FromSeconds(20));
                var changed = false;
                try { changed = await mine.Signals.ReadAsync(wait.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* nothing new: keep the connection alive */ }
                await SendAsync(changed ? "event: changed\ndata: 1\n\n" : ": alive\n\n");
            }
        }
        catch (OperationCanceledException) { /* browser closed, token expired or application stopped */ }

        async Task SendAsync(string text)
        {
            await Response.WriteAsync(text, stop.Token);
            await Response.Body.FlushAsync(stop.Token);
        }
    }

    /// <summary>Mark specific notifications (or all) as read for the signed-in user.</summary>
    [HttpPost("read")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkRead([FromBody] MarkReadRequest request, CancellationToken ct)
    {
        await notifications.MarkReadAsync(CurrentUser, request, ct);
        return Envelope(true, "Notifications updated.");
    }
}
