using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Logging;

/// <summary>
/// Logs every /api request and response (method, path, status, duration, user, IP, masked payloads) to the API log file
/// and dbo.ApplicationLogs. Multipart uploads and binary downloads are not captured; secrets are masked.
/// </summary>
public sealed class RequestResponseLoggingMiddleware(
    RequestDelegate next, ILoggerFactory loggers, IApplicationLogQueue dbLog, ISensitiveDataMasker masker, IOptions<AppLoggingOptions> options)
{
    private readonly ILogger _api = loggers.CreateLogger(DailyFileLoggerProvider.ApiCategory);
    private readonly int _max = options.Value.MaxPayloadChars;

    public async Task InvokeAsync(HttpContext context)
    {
        // The notification stream stays open for minutes and must not be collected in memory.
        if (!context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments(Controllers.NotificationsController.StreamPath))
        {
            await next(context);
            return;
        }

        var sw = Stopwatch.StartNew();
        var request = await ReadRequestAsync(context.Request);
        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        string? response = null;
        try
        {
            await next(context);
        }
        finally
        {
            sw.Stop();
            buffer.Position = 0;
            if (IsText(context.Response.ContentType) && buffer.Length <= 512 * 1024)
                response = await new StreamReader(buffer, Encoding.UTF8, leaveOpen: true).ReadToEndAsync();
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody);
            context.Response.Body = originalBody;
            Write(context, request, response, sw.ElapsedMilliseconds);
        }
    }

    private void Write(HttpContext ctx, string? request, string? response, long ms)
    {
        var status = ctx.Response.StatusCode;
        var uid = long.TryParse(ctx.User.FindFirst(NfaClaims.UserId)?.Value, out var u) ? u : (long?)null;
        var user = ctx.User.FindFirst("name")?.Value;
        var ip = ctx.Connection.RemoteIpAddress?.ToString();
        var maskedReq = OneLine(masker.Mask(request));
        var maskedRes = status >= 400 || options.Value.LogSuccessResponses ? OneLine(masker.Mask(response)) : string.Empty;
        var path = OneLine(ctx.Request.Path.Value);
        var query = OneLine(masker.Mask(ctx.Request.QueryString.Value));
        string? message = null;
        if (!string.IsNullOrEmpty(response))
        {
            try { using var doc = JsonDocument.Parse(response); if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString(); }
            catch (JsonException) { /* not an envelope */ }
        }

        var level = status >= 500 ? LogLevel.Error : status >= 400 ? LogLevel.Warning : LogLevel.Information;
        _api.Log(level, "{Method} {Path}{Query} -> {Status} in {Ms} ms | user={User} ip={Ip} | req={Req} | res={Res}",
            ctx.Request.Method, path, query, status, ms, user ?? "-", ip, maskedReq, maskedRes);

        dbLog.Enqueue(new ApplicationLogEntry(
            CorrelationIdMiddleware.Get(ctx), uid, user, level.ToString(), "API",
            ctx.GetRouteValue("controller")?.ToString(), ctx.GetRouteValue("action")?.ToString(),
            path + query, ctx.Request.Method, maskedReq, maskedRes, status, message, ms,
            null, null, ip, DateTime.Now));
    }

    /// <summary>Text from the caller must not be able to start a new log line.</summary>
    internal static string OneLine(string? s) => (s ?? string.Empty).Replace("\r", "\\r").Replace("\n", "\\n");

    private async Task<string?> ReadRequestAsync(HttpRequest req)
    {
        if (req.ContentLength is null or 0 || !IsText(req.ContentType)) return req.HasFormContentType ? "[multipart/form-data]" : null;
        req.EnableBuffering();
        using var reader = new StreamReader(req.Body, Encoding.UTF8, leaveOpen: true);
        var chars = new char[Math.Min(_max + 1, 64 * 1024)];
        var read = await reader.ReadBlockAsync(chars, 0, chars.Length);
        req.Body.Position = 0;
        return new string(chars, 0, read);
    }

    private static bool IsText(string? contentType) =>
        contentType is not null && (contentType.Contains("json", StringComparison.OrdinalIgnoreCase) || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase));
}
