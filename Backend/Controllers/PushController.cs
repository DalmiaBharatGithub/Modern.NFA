using Microsoft.AspNetCore.Mvc;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Controllers;

/// <summary>Browser registration for Firebase (FCM) web push. Delivery itself is triggered by approval actions.</summary>
[Route("api/push")]
public sealed class PushController(IPushNotificationService push) : BaseApiController
{
    [NFA.Api.Services.RawText]
    public sealed record PushTokenRequest(string Token);

    /// <summary>Whether push is switched on for this server (Firebase:Enabled).</summary>
    [HttpGet("status")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public IActionResult Status() => Envelope(push.Enabled);

    [HttpPost("register")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Register([FromBody] PushTokenRequest request, CancellationToken ct)
    {
        var token = Validate(request);
        if (!await push.RegisterAsync(CurrentUser.UserId, token, Request.Headers.UserAgent.ToString(), ct))
            throw new BadRequestException("Your mobile number is not available in your NFA profile, so push notifications cannot be enabled. Ask the administrator to add it.");
        return Envelope<object>(null, "Push notifications enabled for this browser.");
    }

    [HttpPost("unregister")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Unregister([FromBody] PushTokenRequest request, CancellationToken ct)
    {
        await push.UnregisterAsync(CurrentUser.UserId, Validate(request), ct);
        return Envelope<object>(null, "Push notifications disabled for this browser.");
    }

    private static string Validate(PushTokenRequest? r)
    {
        var t = r?.Token?.Trim() ?? string.Empty;
        if (t.Length is < 20 or > 512) throw new BadRequestException("Invalid push token.");
        return t;
    }
}
