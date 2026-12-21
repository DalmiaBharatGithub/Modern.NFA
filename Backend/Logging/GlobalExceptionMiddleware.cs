using System.Text.Json;
using Microsoft.Data.SqlClient;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Logging;

/// <summary>Converts every unhandled exception into the standard envelope. Internal details are logged, never returned.</summary>
public sealed class GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger, IApplicationLogQueue dbLog)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client went away – nothing to send.
        }
        catch (Exception ex)
        {
            var (status, message, errors) = ex switch
            {
                AppException a => (a.StatusCode, a.Message, a.Errors),
                BadHttpRequestException b => (b.StatusCode, "The request could not be read. Please check the data and try again.", (object?)null),
                SqlException => (StatusCodes.Status500InternalServerError, "A database error occurred. Please try again or contact the administrator.", null),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred. Please try again or contact the administrator.", null),
            };

            var cid = CorrelationIdMiddleware.Get(context);
            if (status >= 500)
            {
                logger.LogError(ex, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
                var uid = long.TryParse(context.User.FindFirst(NfaClaims.UserId)?.Value, out var u) ? u : (long?)null;
                dbLog.Enqueue(new ApplicationLogEntry(cid, uid, context.User.FindFirst("name")?.Value, "Error", "Error",
                    context.GetRouteValue("controller")?.ToString(), context.GetRouteValue("action")?.ToString(),
                    context.Request.Path, context.Request.Method, null, null, status, message, null,
                    ex.Message, ex.StackTrace, context.Connection.RemoteIpAddress?.ToString(), DateTime.Now));
            }
            else
            {
                logger.LogWarning("{Status} {Method} {Path}: {Message}", status, context.Request.Method, context.Request.Path, ex.Message);
            }

            if (context.Response.HasStarted) throw;
            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(ApiResponse<object>.Fail(status, message, errors, cid), JsonDefaults.Options));
        }
    }
}
