namespace NFA.Api.Models;

/// <summary>Business exception carrying an HTTP status and a user-friendly message (never internal details).</summary>
public class AppException : Exception
{
    public int StatusCode { get; }
    public object? Errors { get; }
    public AppException(int statusCode, string message, object? errors = null) : base(message)
    {
        StatusCode = statusCode;
        Errors = errors;
    }
}

public sealed class BadRequestException(string message, object? errors = null) : AppException(StatusCodes.Status400BadRequest, message, errors);
public sealed class UnauthorizedAppException(string message) : AppException(StatusCodes.Status401Unauthorized, message);
public sealed class ForbiddenException(string message) : AppException(StatusCodes.Status403Forbidden, message);
public sealed class NotFoundException(string message) : AppException(StatusCodes.Status404NotFound, message);
public sealed class ConflictException(string message) : AppException(StatusCodes.Status409Conflict, message);
public sealed class BusinessRuleException(string message, object? errors = null) : AppException(StatusCodes.Status422UnprocessableEntity, message, errors);
public sealed class ServiceUnavailableException(string message) : AppException(StatusCodes.Status503ServiceUnavailable, message);
