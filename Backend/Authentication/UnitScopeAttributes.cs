using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NFA.Api.Interfaces;
using NFA.Api.Services;

namespace NFA.Api.Authentication;

/// <summary>Settings or data of all operating units: not for an MDM user of one unit (Rule 12).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllUnitsOnlyAttribute() : TypeFilterAttribute(typeof(AllUnitsOnlyFilter));

public sealed class AllUnitsOnlyFilter(UnitScope scope, ICurrentUserAccessor current) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (current.TryGetUser() is not null) await scope.EnsureAllUnitsAsync(context.HttpContext.RequestAborted);
    }
}

/// <summary>The user in the route ({userId}) must belong to the operating unit of an MDM user of one unit (Rule 12).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class OwnUnitUserAttribute() : TypeFilterAttribute(typeof(OwnUnitUserFilter));

public sealed class OwnUnitUserFilter(UnitScope scope, ICurrentUserAccessor current) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (current.TryGetUser() is not null && long.TryParse(Convert.ToString(context.RouteData.Values["userId"]), out var id)) await scope.EnsureUserAsync(id, context.HttpContext.RequestAborted);
    }
}
