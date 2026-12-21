namespace NFA.Api.Interfaces;

/// <summary>Firebase Cloud Messaging web push, addressed by NFA_USER_MASTER.NUM_FB_ID.</summary>
public interface IPushNotificationService
{
    bool Enabled { get; }

    /// <summary>Returns the user's Firebase ID, creating it from NUM_MOBILE and saving it in NUM_FB_ID when missing. Null when the user has no usable mobile number.</summary>
    Task<string?> EnsureFirebaseIdAsync(long userId, CancellationToken ct);

    /// <summary>Links this browser to the user's Firebase ID. False when the user has no usable mobile number.</summary>
    Task<bool> RegisterAsync(long userId, string token, string? userAgent, CancellationToken ct);
    Task UnregisterAsync(long userId, string token, CancellationToken ct);

    /// <summary>Sends to the Firebase ID of each user. Never throws for delivery problems; link is relative to the site root (e.g. "approvals").</summary>
    Task NotifyAsync(IEnumerable<long> userIds, string title, string body, string link, CancellationToken ct);
}
