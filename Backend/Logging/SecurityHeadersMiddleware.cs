namespace NFA.Api.Logging;

/// <summary>
/// Security headers for the API and for the screens when this application serves them (Frontend/public/web.config holds the same policy
/// for a separate IIS site). Scripts run only from this site: an injected inline script or event handler is not executed.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ApiPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>Inline styles stay allowed (Bootstrap, mail preview). Microsoft and Google addresses are for sign-in and push messages.</summary>
    public const string PagePolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; " +
        "connect-src 'self' https://*.dalmiabharat.com:* https://login.microsoftonline.com https://*.googleapis.com; " +
        "frame-src 'self' https://login.microsoftonline.com; worker-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin-allow-popups";
            h["X-Permitted-Cross-Domain-Policies"] = "none";
            var api = context.Request.Path.StartsWithSegments("/api");
            if (api) h["Cache-Control"] = "no-store";
            if (!context.Request.Path.StartsWithSegments("/swagger")) h["Content-Security-Policy"] = api ? ApiPolicy : PagePolicy;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
