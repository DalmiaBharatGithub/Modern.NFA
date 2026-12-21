using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using NFA.Api.Interfaces;
using NFA.Api.Logging;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>Common base: every action returns the standard envelope and the HTTP status equals envelope.statusCode.</summary>
[ApiController]
[Produces("application/json")]
[ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
[ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
[ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
public abstract partial class BaseApiController : ControllerBase
{
    private ICurrentUserAccessor? _current;
    protected CurrentUser CurrentUser => (_current ??= HttpContext.RequestServices.GetRequiredService<ICurrentUserAccessor>()).User;

    protected ObjectResult Envelope<T>(T? data, string message = "Request completed successfully.", int status = StatusCodes.Status200OK) =>
        StatusCode(status, ApiResponse<T>.Ok(data, message, status, CorrelationIdMiddleware.Get(HttpContext)));

    protected ObjectResult Created<T>(T? data, string message) => Envelope(data, message, StatusCodes.Status201Created);

    [GeneratedRegex(@"^[A-Za-z0-9/\-_.]{3,60}$")]
    private static partial Regex DocumentNoPattern();

    /// <summary>NFA numbers contain '/', so the client sends them URL-encoded (%2F) in one path segment.</summary>
    protected static string DocumentNo(string raw)
    {
        var v = Uri.UnescapeDataString(raw ?? string.Empty).Trim();
        if (!DocumentNoPattern().IsMatch(v)) throw new BadRequestException("Invalid NFA number.");
        return v;
    }
}
