using System.Text.RegularExpressions;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Firebase Cloud Messaging web push addressed by the user's Firebase ID (NFA_USER_MASTER.NUM_FB_ID).
/// The Firebase ID is the Firebase Authentication UID of the user's mobile number (NUM_MOBILE): it is looked up (or created) once and saved.
/// FCM cannot deliver to a UID directly, so each browser token is subscribed to the topic "nfa-{NUM_FB_ID}" and notifications are sent to that topic.
/// Like mail, a push failure never fails the business transaction. Firebase:Enabled = false turns everything off.
/// </summary>
public sealed partial class PushNotificationService(IDbExecutor db, IOptions<FirebaseOptions> options, ILogger<PushNotificationService> logger) : IPushNotificationService
{
    private static readonly object Gate = new();
    private static FirebaseApp? _app;

    public bool Enabled => options.Value.Enabled;

    private static string Topic(string fbId) => "nfa-" + fbId;

    /// <summary>NUM_MOBILE is a 10-digit Indian mobile number (varchar(10)); Firebase needs E.164.</summary>
    internal static string? ToE164(string? mobile)
    {
        var digits = NonDigits().Replace(mobile ?? string.Empty, string.Empty);
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];
        return digits.Length == 10 && digits[0] is >= '6' and <= '9' ? "+91" + digits : null;
    }

    public async Task<string?> EnsureFirebaseIdAsync(long userId, CancellationToken ct)
    {
        if (!Enabled || userId <= 0) return null;
        var u = await db.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) ISNULL(NUM_FB_ID,'') FB, ISNULL(NUM_MOBILE,'') MOB, ISNULL(NUM_USER_NAME,'') NM FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid",
            r => (Fb: r.GetString(0).Trim(), Mobile: r.GetString(1), Name: r.GetString(2)), new { Uid = userId }, ct: ct);
        if (u.Fb is { Length: > 0 }) return u.Fb;
        var phone = ToE164(u.Mobile);
        if (phone is null || App() is not { } app) return null;

        var auth = FirebaseAuth.GetAuth(app);
        string uid;
        try { uid = (await auth.GetUserByPhoneNumberAsync(phone, ct)).Uid; }
        catch (FirebaseAuthException ex) when (ex.AuthErrorCode == AuthErrorCode.UserNotFound)
        {
            uid = (await auth.CreateUserAsync(new UserRecordArgs { PhoneNumber = phone, DisplayName = u.Name }, ct)).Uid;
        }
        await db.ExecuteAsync("UPDATE NFA_USER_MASTER SET NUM_FB_ID = @Fb WHERE NUM_USER_ID = @Uid", new { Fb = uid, Uid = userId }, ct: ct);
        logger.LogInformation("Firebase ID saved for user {User}", userId);
        return uid;
    }

    public async Task<bool> RegisterAsync(long userId, string token, string? userAgent, CancellationToken ct)
    {
        if (!Enabled) return false;
        var fbId = await EnsureFirebaseIdAsync(userId, ct);
        if (fbId is null) return false;
        var messaging = Messaging() ?? throw new InvalidOperationException("Firebase is not configured on the server.");

        // A browser token that last belonged to another user must stop receiving that user's notifications.
        var previous = await db.ExecuteScalarAsync(
            "SELECT TOP(1) U.NUM_FB_ID FROM NFA_PUSH_TOKEN T JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = T.NPT_USER_ID WHERE T.NPT_TOKEN = @Token AND T.NPT_USER_ID <> @Uid AND ISNULL(U.NUM_FB_ID,'') <> ''",
            new { Token = token, Uid = userId }, ct: ct) as string;
        if (!string.IsNullOrWhiteSpace(previous)) await messaging.UnsubscribeFromTopicAsync([token], Topic(previous.Trim()));

        await messaging.SubscribeToTopicAsync([token], Topic(fbId));
        await db.ExecuteAsync(
            "UPDATE NFA_PUSH_TOKEN SET NPT_USER_ID = @Uid, NPT_USER_AGENT = @Ua, NPT_LAST_SEEN_UTC = SYSUTCDATETIME() WHERE NPT_TOKEN = @Token; " +
            "IF @@ROWCOUNT = 0 INSERT INTO NFA_PUSH_TOKEN (NPT_USER_ID, NPT_TOKEN, NPT_USER_AGENT, NPT_CREATED_UTC, NPT_LAST_SEEN_UTC) VALUES (@Uid, @Token, @Ua, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { Uid = userId, Token = token, Ua = Trim(userAgent, 300) }, ct: ct);
        return true;
    }

    public async Task UnregisterAsync(long userId, string token, CancellationToken ct)
    {
        if (Enabled && Messaging() is { } messaging)
        {
            var fbId = (await db.ExecuteScalarAsync("SELECT TOP(1) ISNULL(NUM_FB_ID,'') FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid", new { Uid = userId }, ct: ct) as string)?.Trim();
            if (!string.IsNullOrEmpty(fbId))
            {
                try { await messaging.UnsubscribeFromTopicAsync([token], Topic(fbId)); }
                catch (Exception ex) { logger.LogWarning(ex, "Could not unsubscribe a push token for user {User}", userId); }
            }
        }
        await db.ExecuteAsync("DELETE FROM NFA_PUSH_TOKEN WHERE NPT_TOKEN = @Token AND NPT_USER_ID = @Uid", new { Token = token, Uid = userId }, ct: ct);
    }

    public async Task NotifyAsync(IEnumerable<long> userIds, string title, string body, string link, CancellationToken ct)
    {
        if (!Enabled) return;
        var messaging = Messaging();
        if (messaging is null) return;
        foreach (var userId in userIds.Where(u => u > 0).Distinct())
        {
            try
            {
                var fbId = await EnsureFirebaseIdAsync(userId, ct);
                if (fbId is null) continue; // no mobile number on the user, nothing to address
                await messaging.SendAsync(new Message
                {
                    Topic = Topic(fbId),
                    // Data-only: the service worker builds the notification, so no Firebase script is needed on the page.
                    Data = new Dictionary<string, string> { ["title"] = title, ["body"] = body, ["link"] = link },
                    Webpush = new WebpushConfig { Headers = new Dictionary<string, string> { ["Urgency"] = "high", ["TTL"] = "86400" } },
                }, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { logger.LogError(ex, "Push '{Title}' to user {User} failed", title, userId); }
        }
    }

    private FirebaseMessaging? Messaging() => App() is { } a ? FirebaseMessaging.GetMessaging(a) : null;

    private FirebaseApp? App()
    {
        if (_app is not null) return _app;
        lock (Gate)
        {
            if (_app is not null) return _app;
            var o = options.Value;
            GoogleCredential? credential = null;
            if (!string.IsNullOrWhiteSpace(o.CredentialJson)) credential = GoogleCredential.FromJson(o.CredentialJson);
            else if (!string.IsNullOrWhiteSpace(o.CredentialPath) && File.Exists(o.CredentialPath)) credential = GoogleCredential.FromFile(o.CredentialPath);
            if (credential is null)
            {
                logger.LogWarning("Firebase:Enabled is true but no service account was found (Firebase:CredentialPath / Firebase:CredentialJson) – push is skipped");
                return null;
            }
            return _app = FirebaseApp.DefaultInstance ?? FirebaseApp.Create(new AppOptions { Credential = credential, ProjectId = string.IsNullOrWhiteSpace(o.ProjectId) ? null : o.ProjectId });
        }
    }

    private static string? Trim(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();
}
