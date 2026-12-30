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
public sealed class UserDirectory(IDbExecutor db, IOptions<ApplicationOptions> app, IEmployeeMirrorStore? employees = null, ILogger<UserDirectory>? logger = null) : IUserDirectory
{
    private const string ProfileSql =
        "SELECT TOP(1) A.NUM_USER_ID, A.NUM_USER_CODE, A.NUM_USER_WITHOUT_DOMAIN, A.NUM_USER_NAME, A.NUM_USER_MAIL, A.NUM_USER_BUSINESS, " +
        "A.NUM_USER_OU, A.NUM_USER_PRG, A.NUM_USER_TYPE, A.NUM_SUPER_USER, B.NB_DESC, C.NOU_OU_DESC, D.DEP_DESC, D.DEP_NAME, E.NUT_DESC, F.ND_DESC " +
        // LEFT JOIN: a user from HR4U whose department, unit or designation is not set yet can sign in as well.
        "FROM NFA_USER_MASTER A LEFT JOIN NFA_BUSINESS B ON A.NUM_USER_BUSINESS = B.NB_CODE LEFT JOIN NFA_OPERATING_UNITS C ON A.NUM_USER_OU = C.NOU_CODE " +
        "LEFT JOIN NFA_V_DEPARTMENT D ON A.NUM_USER_PRG = D.DEP_CODE LEFT JOIN NFA_USER_TYPE E ON A.NUM_USER_TYPE = E.NUT_CODE LEFT JOIN NFA_DESIGNATION F ON A.NUM_DESIGNATION = F.ND_CODE " +
        "WHERE A.NUM_USER_ACTIVE = 1 ";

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

    /// <summary>Job from the HR4U copy, found by e-mail, else by employee code. Only shown on the screen, so it never stops or delays a sign-in.</summary>
    public async Task<UserProfileDto> WithJobAsync(UserProfileDto user, CancellationToken ct)
    {
        if (employees is null) return user;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            var e = (user.Email.Length > 0 ? await employees.FindByEmailAsync(user.Email, limit.Token) : null)
                ?? (user.UserCode > 0 ? await employees.FindByCodeAsync(user.UserCode.ToString(System.Globalization.CultureInfo.InvariantCulture), limit.Token) : null);
            return e?.Job is { Length: > 0 } job ? user with { Job = job } : user;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogWarning("The job of user {User} could not be read from the HR4U copy: {Message}", user.UserId, ex.Message);
            return user;
        }
    }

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

    /// <summary>The rule M is given to the user @Uid: directly, or by the user type unless it was taken away from this user. A Super User has the rules of ADMIN (@Admin).</summary>
    internal const string AssignedSql =
        "(EXISTS (SELECT 1 FROM NFA_RULE_USER RU WHERE RU.NRU_RULE_ID = M.NRM_ID AND RU.NRU_USER_ID = @Uid AND RU.NRU_EXCLUDED <> 1) " +
        "OR (EXISTS (SELECT 1 FROM NFA_RULE_USER_TYPE RT JOIN NFA_USER_MASTER UT ON UT.NUM_USER_ID = @Uid WHERE RT.NRT_RULE_ID = M.NRM_ID AND RT.NRT_USER_TYPE = CASE WHEN UT.NUM_SUPER_USER = 1 THEN @Admin ELSE TRY_CONVERT(int, UT.NUM_USER_TYPE) END) " +
        "AND NOT EXISTS (SELECT 1 FROM NFA_RULE_USER RX WHERE RX.NRU_RULE_ID = M.NRM_ID AND RX.NRU_USER_ID = @Uid AND RX.NRU_EXCLUDED = 1)))";

    /// <summary>
    /// One round trip: user status/type (U), group restrictions with membership (R), group grants (G), individual rows (I).
    /// <paramref name="formId"/> = null loads every form.
    /// </summary>
    private async Task<(AccessFacts Facts, int UserType)> LoadFactsAsync(long userId, string? formId, CancellationToken ct)
    {
        // Custom NFA may depend on CAPEX (Rule 8), a submenu on its parent, a button on several settings: load everything.
        if (formId is not null && (Forms.CustomDocument.Equals(formId, StringComparison.OrdinalIgnoreCase) || MenuCatalog.ParentOf(formId) is not null || ApprovalButtons.Is(formId))) formId = null;
        var rows = await db.QueryAsync(
            "SELECT 'U' K, CAST('' AS NVARCHAR(100)) F, CAST('' AS NVARCHAR(50)) T, ISNULL(NUM_USER_ACTIVE, 2) V, CASE WHEN NUM_SUPER_USER = 1 THEN @Admin ELSE ISNULL(NUM_USER_TYPE, 0) END V2 " +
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
            "GROUP BY COALESCE(FF.NFA_FORM_NAME, UA.NUA_FORM_ID), UPPER(UA.NUA_ACCESS_TYPE) " +
            // F = facts for the automatic rules (2, 3, 4, 11) and for reviews addressed to or requested by the user.
            "UNION ALL SELECT 'F', 'SME', '', ISNULL(NUM_SME_FLAG, 0), ISNULL(NUM_SME_INITIATOR, 0) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid " +
            "UNION ALL SELECT 'F', 'MDM', '', 1, 0 WHERE EXISTS (SELECT 1 FROM NFA_USER_GROUP G JOIN NFA_GROUP X ON X.NG_CODE = G.NUG_GROUP_CODE WHERE G.NUG_USER_ID = @Uid AND X.NG_NAME = 'MDM' AND X.NG_ACTIVE = 1) " +
            "UNION ALL SELECT 'F', 'ADMIN_ACCESS', '', 1, 0 WHERE EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE WHERE AMT_USER_ID = @Uid AND AMT_ACTIVE = 1 AND AMT_ADMIN_ACCESS = 1) " +
            "UNION ALL SELECT 'F', 'APPROVER', '', 1, 0 WHERE EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL WHERE NFA_APPROVER_ID = @Uid AND NFA_APPROVER_LEVEL > 0) " +
            "  OR EXISTS (SELECT 1 FROM NFA_ROUTING WHERE NR_ACTIVE = 1 AND TRY_CONVERT(bigint, NR_APPROVER_ID) = @Uid) " +
            "UNION ALL SELECT DISTINCT 'F', CASE WHEN ISNULL(NPR_KIND, 0) = 1 THEN 'SME_REVIEW' ELSE 'PEER_REVIEW' END, '', 1, 0 FROM NFA_PEER_REVIEW WHERE NPR_REVIEWER_ID = @Uid OR NPR_INITIATOR_ID = @Uid " +
            // C = menus given by custom rules and Rules 1, 12 and 13 (a MENU item covers every active submenu of that menu); D = system rules that are switched off.
            // A = built-in rules 2-4, 12 and 13 given to the user type or to the user. Nothing is copied to the user, so a changed user type or a new user from HR4U has the right rules at once.
            $"UNION ALL SELECT 'A', CAST(M.NRM_CODE AS NVARCHAR(100)), '', 1, 0 FROM NFA_RULE_MASTER M WHERE M.NRM_CODE IN ('{RuleCodes.NfaApproval}', '{RuleCodes.SmeInitiator}', '{RuleCodes.SmeReview}', '{RuleCodes.UnitMdm}', '{RuleCodes.UniversalMdm}') AND M.NRM_ACTIVE = 1 AND {AssignedSql} " +
            "UNION ALL SELECT DISTINCT 'C', CAST(CASE WHEN I.NRI_COMPONENT = 'MENU' THEN FR.NFA_FORM_NAME ELSE I.NRI_TARGET END AS NVARCHAR(100)), CAST(M.NRM_NAME AS NVARCHAR(100)), 1, 0 " +
            $"FROM NFA_RULE_MASTER M " +
            "JOIN NFA_RULE_ITEM I ON I.NRI_RULE_ID = M.NRM_ID " +
            "LEFT JOIN NFA_FORMS FR ON I.NRI_COMPONENT = 'MENU' AND FR.NFA_MAIN_MENU_ID = TRY_CONVERT(bigint, I.NRI_TARGET) AND ISNULL(FR.NFA_FORM_ACTIVE, 1) = 1 " +
            $"WHERE (M.NRM_TYPE = 'CUSTOM' OR M.NRM_CODE IN ('{RuleCodes.DefaultPermissions}', '{RuleCodes.UnitMdm}', '{RuleCodes.UniversalMdm}')) AND M.NRM_ACTIVE = 1 AND {AssignedSql} AND (I.NRI_COMPONENT <> 'MENU' OR FR.NFA_FORM_NAME IS NOT NULL) " +
            // S = what the built-in rules apply to.
            "UNION ALL SELECT DISTINCT 'S', CAST(CASE WHEN I.NRI_COMPONENT = 'MENU' THEN FR.NFA_FORM_NAME ELSE I.NRI_TARGET END AS NVARCHAR(100)), CAST(M.NRM_CODE AS NVARCHAR(100)), 1, 0 " +
            "FROM NFA_RULE_MASTER M JOIN NFA_RULE_ITEM I ON I.NRI_RULE_ID = M.NRM_ID " +
            "LEFT JOIN NFA_FORMS FR ON I.NRI_COMPONENT = 'MENU' AND FR.NFA_MAIN_MENU_ID = TRY_CONVERT(bigint, I.NRI_TARGET) AND ISNULL(FR.NFA_FORM_ACTIVE, 1) = 1 " +
            "WHERE M.NRM_TYPE = 'SYSTEM' AND (I.NRI_COMPONENT <> 'MENU' OR FR.NFA_FORM_NAME IS NOT NULL) " +
            "UNION ALL SELECT 'D', CAST(NRM_CODE AS NVARCHAR(100)), '', 1, 0 FROM NFA_RULE_MASTER WHERE NRM_TYPE = 'SYSTEM' AND NRM_ACTIVE <> 1",
            r => (K: r.Str("K"), F: r.Str("F"), T: r.Str("T"), V: r.Int("V"), V2: r.Int("V2")),
            new DbParams().Add("Uid", userId).Add("Form", formId, System.Data.DbType.String, 100).Add("Admin", app.Value.AdminUserType), ct: ct);

        var user = rows.FirstOrDefault(x => x.K == "U");
        (int V, int V2) Fact(string name) { var x = rows.FirstOrDefault(r => r.K == "F" && r.F == name); return (x.V, x.V2); }
        var given = rows.Where(x => x.K == "A").Select(x => x.F).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var off = rows.Where(x => x.K == "D").Select(x => x.F).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var facts = new AccessFacts
        {
            RulesOff = off,
            RuleItems = rows.Where(x => x.K == "S").GroupBy(x => x.T, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key,
                g => (IReadOnlySet<string>)g.Select(x => x.F == RuleCodes.SmeButton ? ApprovalButtons.Sme : x.F).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase),
            OneUnitOnly = given.Contains(RuleCodes.UnitMdm) && !given.Contains(RuleCodes.UniversalMdm),
            IsMdm = Fact("MDM").V == 1,
            AdministrationGranted = Fact("ADMIN_ACCESS").V == 1,
            IsApprover = (Fact("APPROVER").V == 1 || given.Contains(RuleCodes.NfaApproval)) && !off.Contains(RuleCodes.NfaApproval),
            SmeFlag = (PermissionRules.FlagOn(Fact("SME").V) || given.Contains(RuleCodes.SmeReview)) && !off.Contains(RuleCodes.SmeReview),
            SmeInitiator = (PermissionRules.FlagOn(Fact("SME").V2) || given.Contains(RuleCodes.SmeInitiator)) && !off.Contains(RuleCodes.SmeInitiator),
            HasPeerReviews = Fact("PEER_REVIEW").V == 1,
            HasSmeReviews = Fact("SME_REVIEW").V == 1,
            RuleGrants = rows.Where(x => x.K == "C").GroupBy(x => x.F, StringComparer.OrdinalIgnoreCase)
                             .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.T).Distinct()), StringComparer.OrdinalIgnoreCase),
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

    /// <summary>A Super User is an ADMIN everywhere in the application, whatever the user type is.</summary>
    private UserProfileDto Map(DbDataReader r) => new(
        r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_WITHOUT_DOMAIN"), r.Str("NUM_USER_MAIL"),
        r.Int("NUM_USER_BUSINESS"), r.Str("NB_DESC"), r.Int("NUM_USER_OU"), r.Str("NOU_OU_DESC"), r.Int("NUM_USER_PRG"), r.Str("DEP_DESC"),
        r.Str("DEP_NAME"), r.Int("NUM_SUPER_USER") == PermissionRules.Yes ? app.Value.AdminUserType : r.Int("NUM_USER_TYPE"),
        r.Int("NUM_SUPER_USER") == PermissionRules.Yes ? "Super User" : r.Str("NUT_DESC"), r.Str("ND_DESC"), Array.Empty<string>());
}
