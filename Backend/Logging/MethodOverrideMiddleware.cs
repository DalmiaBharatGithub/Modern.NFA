namespace NFA.Api.Logging;

/// <summary>
/// IIS with WebDAV, and some proxies, refuse PUT and DELETE (405) before the request reaches the API. The website then repeats the request as POST with the
/// header X-HTTP-Method-Override. Only POST to PUT, DELETE or PATCH is possible; sign-in, permissions and logging see the real method.
/// </summary>
public sealed class MethodOverrideMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-HTTP-Method-Override";

    public Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Headers[HeaderName].ToString().Trim().ToUpperInvariant();
        if (HttpMethods.IsPost(context.Request.Method) && method is ("PUT" or "DELETE" or "PATCH")) context.Request.Method = method;
        return next(context);
    }
}
