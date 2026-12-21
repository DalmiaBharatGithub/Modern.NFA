namespace NFA.Api.Interfaces;

/// <summary>Row for the ApplicationLogs table.</summary>
public sealed record ApplicationLogEntry(
    string CorrelationId, long? UserId, string? UserName, string LogLevel, string LogType,
    string? ControllerName, string? ActionName, string? ApiEndpoint, string? HttpMethod,
    string? RequestPayload, string? ResponsePayload, int? HttpStatusCode, string? ResponseMessage,
    long? ExecutionTimeMs, string? ExceptionMessage, string? StackTrace, string? IpAddress, DateTime CreatedDate);

/// <summary>Non-blocking database log sink (bounded queue + background writer). Never throws.</summary>
public interface IApplicationLogQueue
{
    void Enqueue(ApplicationLogEntry entry);
}

/// <summary>Masks passwords, tokens and other secrets in JSON / text before it is logged.</summary>
public interface ISensitiveDataMasker
{
    string Mask(string? content);
}
