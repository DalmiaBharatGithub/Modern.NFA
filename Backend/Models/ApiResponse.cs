namespace NFA.Api.Models;

/// <summary>Standard envelope returned by every endpoint. HTTP status always equals <see cref="StatusCode"/>.</summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public int StatusCode { get; init; }
    public string Message { get; init; } = string.Empty;
    public T? Data { get; init; }
    public object? Errors { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public string CorrelationId { get; init; } = string.Empty;

    public static ApiResponse<T> Ok(T? data, string message, int status, string correlationId) =>
        new() { Success = true, StatusCode = status, Message = message, Data = data, CorrelationId = correlationId };

    public static ApiResponse<T> Fail(int status, string message, object? errors, string correlationId) =>
        new() { Success = false, StatusCode = status, Message = message, Errors = errors, CorrelationId = correlationId };
}
