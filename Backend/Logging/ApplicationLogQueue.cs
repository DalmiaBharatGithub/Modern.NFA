using System.Threading.Channels;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Logging;

/// <summary>Bounded in-memory queue drained by <see cref="ApplicationLogWriter"/> into dbo.ApplicationLogs.</summary>
public sealed class ApplicationLogQueue(IOptions<AppLoggingOptions> options) : IApplicationLogQueue
{
    private readonly bool _enabled = options.Value.DatabaseEnabled;
    internal Channel<ApplicationLogEntry> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<ApplicationLogEntry>(
        new BoundedChannelOptions(10000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Enqueue(ApplicationLogEntry entry)
    {
        if (_enabled) Channel.Writer.TryWrite(entry);
    }
}

/// <summary>Background writer: inserts queued log rows with parameterised SQL. DB failures fall back to the file log only.</summary>
public sealed class ApplicationLogWriter(ApplicationLogQueue queue, IServiceScopeFactory scopes, ILogger<ApplicationLogWriter> logger) : BackgroundService
{
    private const string Sql =
        "INSERT INTO dbo.ApplicationLogs (CorrelationId, UserId, UserName, LogLevel, LogType, ControllerName, ActionName, ApiEndpoint, HttpMethod, " +
        "RequestPayload, ResponsePayload, HttpStatusCode, ResponseMessage, ExecutionTimeMs, ExceptionMessage, StackTrace, IpAddress, CreatedDate) VALUES " +
        "(@CorrelationId, @UserId, @UserName, @LogLevel, @LogType, @ControllerName, @ActionName, @ApiEndpoint, @HttpMethod, " +
        "@RequestPayload, @ResponsePayload, @HttpStatusCode, @ResponseMessage, @ExecutionTimeMs, @ExceptionMessage, @StackTrace, @IpAddress, @CreatedDate)";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        await foreach (var e in queue.Channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IDbExecutor>();
                await db.ExecuteAsync(Sql, new Data.DbParams()
                    .Add("CorrelationId", e.CorrelationId).Add("UserId", e.UserId).Add("UserName", e.UserName)
                    .Add("LogLevel", e.LogLevel).Add("LogType", e.LogType).Add("ControllerName", e.ControllerName)
                    .Add("ActionName", e.ActionName).Add("ApiEndpoint", e.ApiEndpoint).Add("HttpMethod", e.HttpMethod)
                    .Add("RequestPayload", e.RequestPayload, System.Data.DbType.String, -1)
                    .Add("ResponsePayload", e.ResponsePayload, System.Data.DbType.String, -1)
                    .Add("HttpStatusCode", e.HttpStatusCode).Add("ResponseMessage", e.ResponseMessage)
                    .Add("ExecutionTimeMs", e.ExecutionTimeMs).Add("ExceptionMessage", e.ExceptionMessage, System.Data.DbType.String, -1)
                    .Add("StackTrace", e.StackTrace, System.Data.DbType.String, -1).Add("IpAddress", e.IpAddress)
                    .Add("CreatedDate", e.CreatedDate), ct: stoppingToken);
                failures = 0;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                // Avoid log storms if the database is down: report once per 100 failures.
                if (failures++ % 100 == 0) logger.LogWarning("ApplicationLogs insert failed ({Count}): {Message}", failures, ex.Message);
            }
        }
    }
}
