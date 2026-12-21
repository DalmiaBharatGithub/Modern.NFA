using System.Data.Common;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// NFA_USER_MASTER profile + NFA_USER_AUTHORISATION permissions (legacy getEmail / mstrSQL.getAuthorisation).
/// After LDAP / SSO validation NUM_USER_MAIL is searched first, then NUM_USER_WITHOUT_DOMAIN.
/// Users missing from NFA_USER_MASTER are added by an administrator (User Maintenance → Import from HR4U).
/// </summary>
public sealed class UserDirectory(IDbExecutor db, IOptions<ApplicationOptions> app) : IUserDirectory
{
    private const string ProfileSql =
        "SELECT TOP(1) A.NUM_USER_ID, A.NUM_USER_CODE, A.NUM_USER_WITHOUT_DOMAIN, A.NUM_USER_NAME, A.NUM_USER_MAIL, A.NUM_USER_BUSINESS, " +
        "A.NUM_USER_OU, A.NUM_USER_PRG, A.NUM_USER_TYPE, B.NB_DESC, C.NOU_OU_DESC, D.NPG_DESC, E.NUT_DESC, F.ND_DESC, D.NPG_DESC2 " +
        "FROM NFA_USER_MASTER A, NFA_BUSINESS B, NFA_OPERATING_UNITS C, NFA_PR_GROUP D, NFA_USER_TYPE E, NFA_DESIGNATION F " +
        "WHERE A.NUM_USER_BUSINESS = B.NB_CODE AND A.NUM_USER_OU = C.NOU_CODE AND A.NUM_USER_PRG = D.NPG_CODE AND A.NUM_USER_TYPE = E.NUT_CODE " +
        "AND A.NUM_DESIGNATION = F.ND_CODE AND A.NUM_USER_ACTIVE = 1 ";

    public async Task<UserProfileDto?> FindByLoginOrEmailAsync(string loginOrEmail, CancellationToken ct)
    {
        var v = loginOrEmail.Trim();
        var isMail = v.Contains('@');

        // 1) NFA_USER_MASTER.NUM_USER_MAIL (e-mail returned by AD / Entra ID).
        if (isMail)
        {
            var byMail = await db.QueryFirstOrDefaultAsync(ProfileSql + "AND A.NUM_USER_MAIL = @Mail", Map, new { Mail = v }, ct: ct);
            if (byMail is not null) return byMail;
        }

        // 2) Legacy: NUM_USER_WITHOUT_DOMAIN = part before '@' of the AD mail (or the value itself).
        var login = isMail ? v[..v.IndexOf('@')] : v;
        return await db.QueryFirstOrDefaultAsync(ProfileSql + "AND A.NUM_USER_WITHOUT_DOMAIN = @Login", Map, new { Login = login }, ct: ct);
    }

    public Task<UserProfileDto?> FindByIdAsync(long userId, CancellationToken ct) =>
        db.QueryFirstOrDefaultAsync(ProfileSql + "AND A.NUM_USER_ID = @Id", Map, new { Id = userId }, ct: ct);

    /// <summary>Rights for one form, decided by <see cref="PermissionRules"/> (values 1 = yes, 0 = no for the UI).</summary>
    public async Task<PermissionDto> GetPermissionsAsync(long userId, string formId, CancellationToken ct)
    {
        var (f, userType) = await LoadFactsAsync(userId, formId, ct);
        int R(string t) => PermissionRules.Right(f, formId, t);
        return new PermissionDto(formId, PermissionRules.CanAccess(f, formId) ? 1 : 0, R("NUA_CREATE"), R("NUA_MODIFY"), R("NUA_DELETE"), R("NUA_VIEW"), userType);
    }

    /// <summary>Backend check used by [FormPermission] and the NFA screens: active user, group restriction (MDM), individual denial, groups.</summary>
    public async Task<bool> HasAccessAsync(CurrentUser user, string formId, CancellationToken ct)
    {
        var (f, _) = await LoadFactsAsync(user.UserId, formId, ct);
        return PermissionRules.CanAccess(f, formId);
    }

    /// <summary>Form ids the user can open (menu visibility).</summary>
    public async Task<IReadOnlyList<string>> AccessibleFormsAsync(long userId, IEnumerable<string> formIds, CancellationToken ct)
    {
        var (f, _) = await LoadFactsAsync(userId, null, ct);
        return formIds.Distinct(StringComparer.OrdinalIgnoreCase).Where(id => PermissionRules.CanAccess(f, id)).ToList();
    }

    public async Task<AccessFacts> AccessFactsAsync(long userId, CancellationToken ct) => (await LoadFactsAsync(userId, null, ct)).Facts;

    /// <summary>
    /// One round trip: user status/type (U), group restrictions with membership (R), group grants (G), individual rows (I).
    /// <paramref name="formId"/> = null loads every form.
    /// </summary>
    private async Task<(AccessFacts Facts, int UserType)> LoadFactsAsync(long userId, string? formId, CancellationToken ct)
    {
        var rows = await db.QueryAsync(
            "SELECT 'U' K, CAST('' AS NVARCHAR(100)) F, CAST('' AS NVARCHAR(50)) T, ISNULL(NUM_USER_ACTIVE, 2) V, ISNULL(NUM_USER_TYPE, 0) V2 " +
            "FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid " +
            "UNION ALL SELECT 'R', CAST(R.NFR_FORM_ID AS NVARCHAR(100)), '', MAX(CASE WHEN G.NUG_USER_ID IS NOT NULL AND X.NG_ACTIVE = 1 THEN 1 ELSE 0 END), 0 " +
            "FROM NFA_FORM_GROUP_RESTRICTION R JOIN NFA_GROUP X ON X.NG_CODE = R.NFR_GROUP_CODE " +
            "LEFT JOIN NFA_USER_GROUP G ON G.NUG_GROUP_CODE = R.NFR_GROUP_CODE AND G.NUG_USER_ID = @Uid " +
            "WHERE (@Form IS NULL OR R.NFR_FORM_ID = @Form) GROUP BY R.NFR_FORM_ID " +
            "UNION ALL SELECT DISTINCT 'G', CAST(A.NGA_FORM_ID AS NVARCHAR(100)), '', 1, 0 FROM NFA_GROUP_AUTHORISATION A " +
            "JOIN NFA_USER_GROUP G ON G.NUG_GROUP_CODE = A.NGA_GROUP_CODE JOIN NFA_GROUP X ON X.NG_CODE = A.NGA_GROUP_CODE " +
            "WHERE G.NUG_USER_ID = @Uid AND A.NGA_ACCESS = 1 AND X.NG_ACTIVE = 1 AND (@Form IS NULL OR A.NGA_FORM_ID = @Form) " +
            // NUA_FORM_ID may hold the legacy form-name string OR (new model) the NFA_FORM_CODE; resolve both to the canonical NFA_FORM_NAME.
            "UNION ALL SELECT 'I', CAST(COALESCE(FF.NFA_FORM_NAME, UA.NUA_FORM_ID) AS NVARCHAR(100)), CAST(UPPER(UA.NUA_ACCESS_TYPE) AS NVARCHAR(50)), " +
            "MAX(CASE WHEN UA.NUA_ACCESS = 2 THEN 2 WHEN UA.NUA_ACCESS = 1 THEN 1 ELSE 0 END), 0 FROM NFA_USER_AUTHORISATION UA " +
            "LEFT JOIN NFA_FORMS FF ON TRY_CONVERT(bigint, UA.NUA_FORM_ID) = FF.NFA_FORM_CODE " +
            "WHERE UA.NUA_USER_ID = @Uid AND (@Form IS NULL OR COALESCE(FF.NFA_FORM_NAME, UA.NUA_FORM_ID) = @Form) " +
            "GROUP BY COALESCE(FF.NFA_FORM_NAME, UA.NUA_FORM_ID), UPPER(UA.NUA_ACCESS_TYPE)",
            r => (K: r.Str("K"), F: r.Str("F"), T: r.Str("T"), V: r.Int("V"), V2: r.Int("V2")),
            new DbParams().Add("Uid", userId).Add("Form", formId, System.Data.DbType.String, 100), ct: ct);

        var user = rows.FirstOrDefault(x => x.K == "U");
        var facts = new AccessFacts
        {
            UserActive = user.K == "U" && user.V == PermissionRules.Yes,
            IsAdminType = user.K == "U" && user.V2 == app.Value.AdminUserType,
            Restrictions = rows.Where(x => x.K == "R").GroupBy(x => x.F, StringComparer.OrdinalIgnoreCase)
                               .ToDictionary(g => g.Key, g => g.Any(x => x.V == 1), StringComparer.OrdinalIgnoreCase),
            GroupGrants = rows.Where(x => x.K == "G").Select(x => x.F).ToHashSet(StringComparer.OrdinalIgnoreCase),
            Individual = rows.Where(x => x.K == "I" && x.V > 0)
                             .GroupBy(x => (x.F.ToLowerInvariant(), x.T))
                             .ToDictionary(g => (g.First().F, g.Key.T), g => g.Max(x => x.V), new FormTypeComparer()),
        };
        return (facts, user.K == "U" ? user.V2 : 0);
    }

    private sealed class FormTypeComparer : IEqualityComparer<(string Form, string Type)>
    {
        public bool Equals((string Form, string Type) a, (string Form, string Type) b) =>
            string.Equals(a.Form, b.Form, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Type, b.Type, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string Form, string Type) k) =>
            HashCode.Combine(k.Form.ToLowerInvariant(), k.Type.ToUpperInvariant());
    }

    private static UserProfileDto Map(DbDataReader r) => new(
        r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_WITHOUT_DOMAIN"), r.Str("NUM_USER_MAIL"),
        r.Int("NUM_USER_BUSINESS"), r.Str("NB_DESC"), r.Int("NUM_USER_OU"), r.Str("NOU_OU_DESC"), r.Int("NUM_USER_PRG"), r.Str("NPG_DESC"),
        r.Str("NPG_DESC2"), r.Int("NUM_USER_TYPE"), r.Str("NUT_DESC"), r.Str("ND_DESC"), Array.Empty<string>());
}
