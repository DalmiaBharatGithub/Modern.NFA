using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Data;

namespace NFA.Api.Services;

/// <summary>
/// DB-driven menu. MAIN menus live in NFA_MENU_GROUP (NMG_POSITION = 0); SUB menus live in NFA_FORMS
/// linked by NFA_FORMS.NFA_MAIN_MENU_ID = NMG_CODE, each carrying its SPA route in NFA_URL.
/// Items are filtered to what the signed-in user may open (active user, NUT_CODE = AdminUserType = full
/// access, else individual / group grants) via the existing permission engine, keyed by NFA_FORM_NAME.
/// "Human Resource" (and anything in MenuGroupsExcluded) is dropped.
/// </summary>
public sealed class MenuService(IDbExecutor db, IUserDirectory dir, IOptions<ApplicationOptions> app) : IMenuService
{
    public async Task<IReadOnlyList<MenuGroupDto>> GetMenuAsync(CurrentUser user, CancellationToken ct)
    {
        var excluded = app.Value.MenuGroupsExcluded.Select(x => x.Trim().ToUpperInvariant()).ToHashSet();

        var groups = await db.QueryAsync(
            "SELECT NMG_CODE, NMG_DESC, NMG_ICON, ISNULL(NMG_URL,'#') NMG_URL " +
            "FROM NFA_MENU_GROUP WHERE NMG_POSITION = 0 ORDER BY NMG_CODE",
            r => (Code: r.Int("NMG_CODE"), Label: r.Str("NMG_DESC"), Icon: r.StrOrNull("NMG_ICON"), Url: r.Str("NMG_URL")), ct: ct);

        var items = await db.QueryAsync(
            "SELECT NFA_FORM_CODE, NFA_MAIN_MENU_ID, NFA_FORM_NAME, NFA_MENU_NAME, " +
            "IIF(LEN(RTRIM(LTRIM(ISNULL(NFA_URL,''))))<=0,'#',RTRIM(LTRIM(NFA_URL))) NFA_URL, NFA_FORM_ICON " +
            "FROM NFA_FORMS WHERE ISNULL(NFA_FORM_ACTIVE,1) = 1 AND NFA_MAIN_MENU_ID IS NOT NULL " +
            "ORDER BY NFA_MAIN_MENU_ID, ISNULL(NFA_POSITION, 9999), NFA_FORM_CODE",
            r => (Group: r.Int("NFA_MAIN_MENU_ID"), Code: r.Int("NFA_FORM_CODE"), FormId: r.Str("NFA_FORM_NAME"),
                  Label: r.Str("NFA_MENU_NAME"), Url: r.Str("NFA_URL"), Icon: r.StrOrNull("NFA_FORM_ICON")), ct: ct);

        // Access filter — reuse the permission engine (NUT_CODE = 4 => everything; else individual / group grants).
        var allowed = (await dir.AccessibleFormsAsync(user.UserId, items.Select(i => i.FormId), ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = new List<MenuGroupDto>();
        foreach (var g in groups)
        {
            if (excluded.Contains(g.Label.ToUpperInvariant())) continue;

            var children = items.Where(i => i.Group == g.Code && allowed.Contains(i.FormId))
                .Select(i => new MenuItemDto(i.Code, i.Label, i.Icon, i.Url, i.FormId)).ToList();

            if (children.Count > 0)
                result.Add(new MenuGroupDto(g.Code, g.Label, g.Icon, children));
            else if (!items.Any(i => i.Group == g.Code) && g.Url != "#")
                // Standalone main menu with its own route and no sub-items (e.g. Dashboard) — always visible.
                result.Add(new MenuGroupDto(g.Code, g.Label, g.Icon, [new MenuItemDto(g.Code, g.Label, g.Icon, g.Url, null)]));
        }
        return result;
    }
}
