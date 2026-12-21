using Microsoft.AspNetCore.Mvc;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>Requirement 5 — notification bell: recent activities for the signed-in user, with per-user read state.</summary>
[Route("api/notifications")]
public sealed class NotificationsController(INotificationFeedService notifications) : BaseApiController
{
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

    /// <summary>Mark specific notifications (or all) as read for the signed-in user.</summary>
    [HttpPost("read")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkRead([FromBody] MarkReadRequest request, CancellationToken ct)
    {
        await notifications.MarkReadAsync(CurrentUser, request, ct);
        return Envelope(true, "Notifications updated.");
    }
}
