using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>
/// Form-level authorisation (legacy getMy_authorisation): access denied when NUA_ACCESS &lt;= 0 unless the
/// user type is the administrator type (4). Any of the listed forms grants access.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class FormPermissionAttribute : TypeFilterAttribute
{
    public FormPermissionAttribute(params string[] forms) : base(typeof(FormPermissionFilter)) => Arguments = [forms];
}

public sealed class FormPermissionFilter(string[] forms, IUserDirectory directory, ICurrentUserAccessor current) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = current.TryGetUser();
        if (user is null) return; // [Authorize] produces the 401
        foreach (var f in forms)
            if (await directory.HasAccessAsync(user, f, context.HttpContext.RequestAborted)) return;
        throw new ForbiddenException("Access Denied. You do not have authorisation, please contact the administrator and try again.");
    }
}
