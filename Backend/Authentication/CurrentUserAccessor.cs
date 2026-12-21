using System.Security.Claims;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Authentication;

/// <summary>Reads the authenticated NFA user from JWT claims (server-side identity – never trusted from request bodies).</summary>
public sealed class CurrentUserAccessor(IHttpContextAccessor http) : ICurrentUserAccessor
{
    public CurrentUser User => TryGetUser() ?? throw new UnauthorizedAppException("Your session has expired. Please sign in again.");

    public CurrentUser? TryGetUser()
    {
        var p = http.HttpContext?.User;
        if (p?.Identity?.IsAuthenticated != true) return null;
        string S(string t) => p.FindFirstValue(t) ?? string.Empty;
        long L(string t) => long.TryParse(p.FindFirstValue(t), out var v) ? v : 0;
        int I(string t) => int.TryParse(p.FindFirstValue(t), out var v) ? v : 0;
        var id = L(NfaClaims.UserId);
        if (id <= 0) return null;
        return new CurrentUser(id, L(NfaClaims.UserCode), S("name"), S(NfaClaims.LoginName), S("email"),
            I(NfaClaims.BusinessId), I(NfaClaims.OuId), I(NfaClaims.PrgId), I(NfaClaims.UserType),
            S(NfaClaims.BusinessName), S(NfaClaims.OuName), S(NfaClaims.PrgName), S(NfaClaims.DeptName), S(NfaClaims.UserTypeName));
    }
}
