using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// mentuser.aspx – NFA_USER_MASTER maintenance, lines (NFA_USER_LINES), groups (NFA_USER_GROUP), the authorisation screen
/// (individual grants / denials over group permissions) and encrypted saved credentials.
/// Flags are stored as 1 = Yes / Active and 2 = No / Inactive.
/// </summary>
public sealed class UserAdminService(IDbExecutor db, ICredentialStore credentials, IUserDirectory directory, IOptions<ApplicationOptions> app, IRefreshTokenStore sessions, ILogger<UserAdminService> logger) : IUserAdminService
{
    private const string ListSql =
        "SELECT A.NUM_USER_ID, A.NUM_USER_CODE, A.NUM_USER_WITHOUT_DOMAIN, A.NUM_USER_NAME, A.NUM_USER_MAIL, A.NUM_USER_BUSINESS, A.NUM_USER_OU, A.NUM_USER_PRG, " +
        "A.NUM_USER_TYPE, A.NUM_USER_ACTIVE, ISNULL(A.NUM_SME_INITIATOR,2) NUM_SME_INITIATOR, ISNULL(A.NUM_SME_FLAG,2) NUM_SME_FLAG, " +
        "ISNULL(A.NUM_UNIT_UNIVERSAL_APVR,2) NUM_UNIT_UNIVERSAL_APVR, ISNULL(A.NUM_UNIVERSAL_APVR,2) NUM_UNIVERSAL_APVR, ISNULL(A.NUM_DESIGNATION,0) NUM_DESIGNATION, " +
        "A.NUM_RELEASE_STRATEGY_ID, A.CR_DATE, A.CR_USER, A.CH_DATE, A.CH_USER, B.NB_DESC, C.NOU_OU_DESC, D.DEP_NAME, E.NUT_DESC, A.NUM_SUPER_USER, ISNULL(F.ND_DESC,'') ND_DESC, " +
        "ISNULL(F.ND_ACTIVE, 1) ND_ACTIVE, " +
        "(CASE WHEN A.NUM_USER_ACTIVE = 1 THEN 'Active' ELSE 'Inactive' END) USERST, " +
        "(SELECT COUNT(1) FROM dbo.NFA_V_USER_CRED_STATUS X WHERE X.NUC_USER_ID = A.NUM_USER_ID AND X.HAS_CREDENTIAL = 1) HAS_CRED, " +
        "ISNULL((SELECT STRING_AGG(CAST(L.NUL_LINE_CODE AS VARCHAR(12)), ',') FROM NFA_USER_LINES L WHERE L.NUL_USER_ID = A.NUM_USER_ID), '') LINE_IDS, " +
        "ISNULL((SELECT STRING_AGG(M.NLM_DESC, ', ') FROM NFA_USER_LINES L JOIN NFA_LINE_MASTER M ON M.NLM_CODE = L.NUL_LINE_CODE WHERE L.NUL_USER_ID = A.NUM_USER_ID), '') LINE_NAMES, " +
        "ISNULL((SELECT STRING_AGG(CAST(G.NUG_GROUP_CODE AS VARCHAR(12)), ',') FROM NFA_USER_GROUP G WHERE G.NUG_USER_ID = A.NUM_USER_ID), '') GROUP_IDS, " +
        "ISNULL((SELECT STRING_AGG(X.NG_NAME, ', ') FROM NFA_USER_GROUP G JOIN NFA_GROUP X ON X.NG_CODE = G.NUG_GROUP_CODE WHERE G.NUG_USER_ID = A.NUM_USER_ID), '') GROUP_NAMES " +
                    // Join on the numeric value when both sides convert, else on the text value, so a varchar vs numeric
                // code column never makes SQL throw "Error converting data type varchar to numeric" (legacy schemas vary).
        "FROM NFA_USER_MASTER A " +
        // LEFT JOIN: users from HR4U with a value that is not set yet must be listed too, otherwise nobody can complete them.
        "LEFT JOIN NFA_BUSINESS B ON (TRY_CONVERT(bigint, A.NUM_USER_BUSINESS) = TRY_CONVERT(bigint, B.NB_CODE) OR CAST(A.NUM_USER_BUSINESS AS NVARCHAR(50)) = CAST(B.NB_CODE AS NVARCHAR(50))) " +
        "LEFT JOIN NFA_OPERATING_UNITS C ON (TRY_CONVERT(bigint, A.NUM_USER_OU) = TRY_CONVERT(bigint, C.NOU_CODE) OR CAST(A.NUM_USER_OU AS NVARCHAR(50)) = CAST(C.NOU_CODE AS NVARCHAR(50))) " +
        "LEFT JOIN NFA_V_DEPARTMENT D ON TRY_CONVERT(bigint, A.NUM_USER_PRG) = D.DEP_CODE " +
        "LEFT JOIN NFA_USER_TYPE E ON (TRY_CONVERT(bigint, A.NUM_USER_TYPE) = TRY_CONVERT(bigint, E.NUT_CODE) OR CAST(A.NUM_USER_TYPE AS NVARCHAR(50)) = CAST(E.NUT_CODE AS NVARCHAR(50))) " +
        "LEFT JOIN NFA_DESIGNATION F ON (TRY_CONVERT(bigint, F.ND_CODE) = TRY_CONVERT(bigint, A.NUM_DESIGNATION) OR CAST(F.ND_CODE AS NVARCHAR(50)) = CAST(A.NUM_DESIGNATION AS NVARCHAR(50))) ";

    public async Task<IReadOnlyList<UserMasterDto>> ListAsync(CancellationToken ct) =>
        await db.QueryAsync(ListSql + "ORDER BY A.NUM_USER_BUSINESS, A.NUM_USER_OU, A.NUM_USER_NAME", Map, ct: ct);

    public async Task<UserMasterDto> GetAsync(long id, CancellationToken ct) =>
        await db.QueryFirstOrDefaultAsync(ListSql + "WHERE A.NUM_USER_ID = @Id", Map, new { Id = id }, ct: ct)
        ?? throw new NotFoundException("User not found.");

    public async Task<UserMasterDto> CreateAsync(CurrentUser by, UserMasterRequest r, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (r.UserCode <= 0) errors["userCode"] = ["Please enter the employee code."];
        if (string.IsNullOrWhiteSpace(r.UserName)) errors["userName"] = ["Please enter the domain user name."];
        if (string.IsNullOrWhiteSpace(r.Name)) errors["name"] = ["Please enter the user's name."];
        if (string.IsNullOrWhiteSpace(r.Email) || !r.Email.Contains('@')) errors["email"] = ["Please enter a valid e-mail address."];
        if (r.BusinessId <= 0 || r.OuId <= 0 || r.PrgId <= 0) errors["org"] = ["Please select business, operating unit and department."];
        if (r.UserType <= 0) errors["userType"] = ["Please select the user type."];
        if (r.Designation <= 0) errors["designation"] = ["Please select the designation."];
        if (errors.Count > 0) throw new BadRequestException(errors.First().Value[0], errors);
        ValidateFlags(r);
        r.SuperUser ??= PermissionRules.No;
        EnsureMayAssignAdmin(by, r.UserType, currentType: 0);
        EnsureMayAssignSuperUser(by, r.SuperUser.Value, PermissionRules.No);
        await ValidateUserTypeAsync(r.UserType, null, ct);
        await ValidateDesignationAsync(r.Designation, currentDesignation: null, ct);
        await ValidateReleaseStrategyAsync(r.ReleaseStrategyId, ct);
        var lines = await ValidateLinesAsync(r.LineIds, r.OuId, current: [], ct);
        var groups = await ValidateGroupsAsync(r.GroupIds, current: [], ct);

        var login = r.UserName!.Trim();
        var email = r.Email!.Trim();
        var id = await SaveAsync(async s =>
        {
            var dup = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_USER_MASTER WITH (UPDLOCK, HOLDLOCK) WHERE NUM_USER_WITHOUT_DOMAIN = @Login OR NUM_USER_MAIL = @Mail OR NUM_USER_CODE = @Code",
                new { Login = login, Mail = email, Code = r.UserCode }, ct: ct) ?? 0);
            if (dup > 0) throw new ConflictException("A user with the same user name, e-mail or employee code already exists.");

            var newId = Convert.ToInt64(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_USER_MASTER (NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, " +
                "NUM_USER_TYPE, NUM_USER_ACTIVE, NUM_SME_INITIATOR, NUM_SME_FLAG, CR_DATE, CR_USER, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR, NUM_DESIGNATION, NUM_RELEASE_STRATEGY_ID, NUM_SUPER_USER) " +
                "OUTPUT inserted.NUM_USER_ID VALUES (@Code, @Login, @Name, @Mail, @Bus, @Ou, @Prg, @Type, @Active, @SmeInit, @SmeFlag, GETDATE(), @By, @Uu, @Ua, @Desg, @Rs, @Super)",
                new DbParams().Add("Code", r.UserCode).Add("Login", login).Add("Name", r.Name!.Trim().ToUpperInvariant()).Add("Mail", email)
                    .Add("Bus", r.BusinessId).Add("Ou", r.OuId).Add("Prg", r.PrgId).Add("Type", r.UserType).Add("Active", r.Active)
                    .Add("SmeInit", r.SmeInitiator).Add("SmeFlag", r.SmeFlag).Add("By", by.UserName.ToUpperInvariant())
                    .Add("Uu", r.UnitUniversalApprover).Add("Ua", r.UniversalApprover).Add("Desg", r.Designation).Add("Rs", Rs(r.ReleaseStrategyId)).Add("Super", r.SuperUser), ct: ct));
            await SaveLinesAsync(s, by, newId, lines, ct);
            await SaveGroupsAsync(s, by, newId, groups, ct);
            await ApplyNewUserRulesAsync(s, by, newId, ct);
            return newId;
        }, ct);
        logger.LogInformation("User {Id} ({Login}) created by {By}", id, login, by.UserId);
        return await GetAsync(id, ct);
    }

    public async Task<UserMasterDto> UpdateAsync(CurrentUser by, long userId, UserMasterRequest r, CancellationToken ct)
    {
        if (r.UserType <= 0) throw new BadRequestException("Please select the user type.");
        if (r.Designation <= 0) throw new BadRequestException("Please select the designation.");
        ValidateFlags(r);
        var current = await GetAsync(userId, ct);
        r.SuperUser ??= current.SuperUser;
        EnsureMayAssignAdmin(by, r.UserType, current.UserType);
        EnsureMayAssignSuperUser(by, r.SuperUser.Value, current.SuperUser);
        await ValidateUserTypeAsync(r.UserType, current.UserType, ct);
        EnsureNotOwnFlags(by, userId, (r.SmeInitiator, r.SmeFlag, r.UnitUniversalApprover, r.UniversalApprover),
            (current.SmeInitiator, current.SmeFlag, current.UnitUniversalApprover, current.UniversalApprover));
        await ValidateDesignationAsync(r.Designation, current.Designation, ct);
        await ValidateReleaseStrategyAsync(r.ReleaseStrategyId, ct);
        // null = keep; organisation is maintained from the employee master, so lines must belong to the user's current OU
        var lines = r.LineIds is null ? null : await ValidateLinesAsync(r.LineIds, current.OuId, current.LineIds, ct);
        var groups = r.GroupIds is null ? null : await ValidateGroupsAsync(r.GroupIds, current.GroupIds, ct);
        if (groups is not null && userId == by.UserId)
        {
            var mdm = await MdmGroupCodeAsync(ct);
            if (mdm is int m && current.GroupIds.Contains(m) && !groups.Contains(m))
                throw new BusinessRuleException("You cannot remove yourself from the MDM group. Ask another MDM member to do it.");
        }
        if (userId == by.UserId && r.Active != PermissionRules.Yes)
            throw new BusinessRuleException("You cannot set your own user to Inactive.");

        await SaveAsync(async s =>
        {
            // Identity / organisation fields stay as created (maintained from the employee master).
            var n = await s.ExecuteAsync(
                "UPDATE NFA_USER_MASTER SET NUM_USER_TYPE = @Type, NUM_USER_ACTIVE = @Active, NUM_SME_INITIATOR = @SmeInit, NUM_SME_FLAG = @SmeFlag, " +
                "NUM_UNIT_UNIVERSAL_APVR = @Uu, NUM_UNIVERSAL_APVR = @Ua, NUM_DESIGNATION = @Desg, NUM_RELEASE_STRATEGY_ID = @Rs, NUM_SUPER_USER = @Super, " +
                "CH_USER = @By, CH_DATE = GETDATE() WHERE NUM_USER_ID = @Id",
                new DbParams().Add("Type", r.UserType).Add("Active", r.Active).Add("SmeInit", r.SmeInitiator).Add("SmeFlag", r.SmeFlag)
                    .Add("Uu", r.UnitUniversalApprover).Add("Ua", r.UniversalApprover).Add("Desg", r.Designation)
                    .Add("Rs", Rs(r.ReleaseStrategyId)).Add("Super", r.SuperUser).Add("By", by.UserName).Add("Id", userId), ct: ct);
            if (n == 0) throw new NotFoundException("User not found.");
            if (lines is not null) await SaveLinesAsync(s, by, userId, lines, ct);
            if (groups is not null) await SaveGroupsAsync(s, by, userId, groups, ct);
            if (r.Active == PermissionRules.Yes) await EnsureHomeUnitAsync(s, by, userId, ct);
            return true;
        }, ct);
        if (r.Active != PermissionRules.Yes) await sessions.RevokeAllAsync(userId, ct);
        logger.LogInformation("User {Id} updated by {By}", userId, by.UserId);
        return await GetAsync(userId, ct);
    }

    /// <summary>Transaction whose database error is shown with its reason: this screen is for administrators, and "a database error occurred" does not tell what to correct.</summary>
    private async Task<T> SaveAsync<T>(Func<IDbSession, Task<T>> work, CancellationToken ct)
    {
        try { return await db.InTransactionAsync(work, ct: ct); }
        catch (Exception ex) when (ex is not AppException and not OperationCanceledException && SaveError.Find(ex) is not null)
        {
            var sql = SaveError.Find(ex)!;
            logger.LogError(ex, "NFA_USER_MASTER could not be saved");
            var why = SaveError.Explain(sql.Number, sql.Message, new Dictionary<string, string>(), new Dictionary<string, int>());
            throw new BusinessRuleException($"The user was not saved. {(why.Field == "Database" ? "" : why.Field + ": ")}{why.Problem}");
        }
    }

    /// <summary>The Operating Unit entry of a new user (Rule 7); part of the transaction that inserts the user. Rules 1-4 follow the user type (<see cref="UserDirectory"/>).</summary>
    internal static Task ApplyNewUserRulesAsync(IDbSession s, CurrentUser by, long userId, CancellationToken ct) =>
        s.ExecuteAsync("dbo.NFA_SP_APPLY_NEW_USER_RULES", new { UserId = userId, By = by.UserName }, System.Data.CommandType.StoredProcedure, ct);

    /// <summary>A user who is activated or moved needs an entry for the own Operating Unit; an existing entry (also a switched-off one) is kept.</summary>
    internal static Task EnsureHomeUnitAsync(IDbSession s, CurrentUser by, long userId, CancellationToken ct) =>
        s.ExecuteAsync(
            "INSERT INTO ACCESS_MGMT_TABLE (AMT_USER_ID, AMT_OU, CR_USER) SELECT U.NUM_USER_ID, TRY_CONVERT(int, U.NUM_USER_OU), @By FROM NFA_USER_MASTER U " +
            "WHERE U.NUM_USER_ID = @Id AND TRY_CONVERT(int, U.NUM_USER_OU) > 0 " +
            "AND NOT EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE X WHERE X.AMT_USER_ID = U.NUM_USER_ID AND X.AMT_OU = TRY_CONVERT(int, U.NUM_USER_OU))",
            new { Id = userId, By = by.UserName }, ct: ct);

    /// <summary>Rule 10 / 11: an MDM user with Administration access cannot make anyone (or themself) an ADMIN.</summary>
    private void EnsureMayAssignAdmin(CurrentUser by, int newType, int currentType)
    {
        var admin = app.Value.AdminUserType;
        if (by.UserType != admin && newType != currentType && (newType == admin || currentType == admin))
            throw new BusinessRuleException("Only an ADMIN user can give or remove the administrator user type.");
    }

    private void EnsureMayAssignSuperUser(CurrentUser by, int wanted, int current)
    {
        if (wanted is not (PermissionRules.Yes or PermissionRules.No)) throw new BadRequestException("Super User must be 1 (Yes) or 2 (No).");
        if (wanted != current && by.UserType != app.Value.AdminUserType) throw new BusinessRuleException("Only an ADMIN user can give or remove Super User.");
    }

    /// <summary>Only the active user types can be selected; a user keeps an inactive one until it is changed.</summary>
    private async Task ValidateUserTypeAsync(int type, int? current, CancellationToken ct)
    {
        if (type == current) return;
        var active = await db.ExecuteScalarAsync("SELECT ISNULL(NUT_ACTIVE, 1) FROM NFA_USER_TYPE WHERE NUT_CODE = @T", new { T = type }, ct: ct);
        if (active is null or DBNull || Convert.ToInt32(active) != PermissionRules.Yes) throw new BadRequestException("Please select an active user type.");
    }

    /// <summary>The approver flags open documents of a whole unit or business, so nobody except an ADMIN sets them for themself.</summary>
    private void EnsureNotOwnFlags(CurrentUser by, long userId, (int, int, int, int) wanted, (int, int, int, int) current)
    {
        if (userId == by.UserId && by.UserType != app.Value.AdminUserType && wanted != current)
            throw new BusinessRuleException("You cannot change your own approver flags. Ask another administrator to do it.");
    }

    // ---------------------------------------------------------------- authorisation screen

    /// <summary>
    /// One row per form shown on the authorisation screen (NFA_FORM_ACTIVE = 1): the individual setting, the groups that grant it,
    /// the group the form is restricted to (MDM) and the effective result. Not available for inactive users (Module 1.7).
    /// </summary>
    public async Task<IReadOnlyList<UserAuthorisationDto>> AuthorisationsAsync(long userId, CancellationToken ct)
    {
        var user = await GetAsync(userId, ct);
        EnsureActive(user);
        var facts = await directory.AccessFactsAsync(userId, ct);

        var forms = await db.QueryAsync(
            "SELECT F.NFA_FORM_NAME, F.NFA_MENU_NAME, ISNULL(F.NFA_FORM_DESCRIPTION, '') NFA_FORM_DESCRIPTION, ISNULL(MG.NMG_DESC, 'Other') MAIN_MENU, " +
            "ISNULL((SELECT STRING_AGG(G.NG_NAME, ', ') FROM NFA_GROUP_AUTHORISATION A JOIN NFA_USER_GROUP U ON U.NUG_GROUP_CODE = A.NGA_GROUP_CODE " +
            "  JOIN NFA_GROUP G ON G.NG_CODE = A.NGA_GROUP_CODE WHERE U.NUG_USER_ID = @Id AND A.NGA_FORM_ID = F.NFA_FORM_NAME AND A.NGA_ACCESS = 1 AND G.NG_ACTIVE = 1), '') FROM_GROUPS, " +
            "(SELECT STRING_AGG(G.NG_NAME, ', ') FROM NFA_FORM_GROUP_RESTRICTION R JOIN NFA_GROUP G ON G.NG_CODE = R.NFR_GROUP_CODE WHERE R.NFR_FORM_ID = F.NFA_FORM_NAME) RESTRICTED_TO " +
            "FROM NFA_FORMS F LEFT JOIN NFA_MENU_GROUP MG ON MG.NMG_CODE = F.NFA_MAIN_MENU_ID WHERE ISNULL(F.NFA_FORM_ACTIVE, 1) = 1 " +
            "ORDER BY CASE WHEN MG.NMG_DESC IS NULL THEN 1 ELSE 0 END, MG.NMG_DESC, ISNULL(F.NFA_POSITION, 9999), F.NFA_MENU_NAME",
            r => (Form: r.Str("NFA_FORM_NAME"), Menu: r.Str("NFA_MENU_NAME"), Desc: r.Str("NFA_FORM_DESCRIPTION"),
                  Groups: r.Str("FROM_GROUPS"), Restricted: r.StrOrNull("RESTRICTED_TO"), Main: r.Str("MAIN_MENU")),
            new { Id = userId }, ct: ct);

        // Menus, submenus and the NFA Approval buttons in the order of the website; forms of the table that are not in the website's menu follow under "Other".
        var stored = forms.GroupBy(f => f.Form, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        UserAuthorisationDto Row(string form, string label, string menu, string? parent, bool button)
        {
            stored.TryGetValue(form, out var f);
            int Own(string x) => facts.Individual.TryGetValue((x, PermissionRules.AccessType), out var v) ? v : 0;
            return new UserAuthorisationDto(form, label, f.Desc ?? string.Empty, Own(form), (f.Groups ?? string.Empty).Split(", ", StringSplitOptions.RemoveEmptyEntries), f.Restricted,
                PermissionRules.CanAccess(facts, form), PermissionRules.Explain(facts, form), PermissionRules.IsFixed(facts, form), menu,
                facts.RuleGrants.TryGetValue(form, out var rules) ? rules : null, parent, button);
        }
        return MenuCatalog.Menus.SelectMany(m => m.Entries.Select(e => Row(e.Form, e.Label, m.Label, e.Parent, e.Button)))
            .Concat(forms.Where(f => MenuCatalog.Find(f.Form) is null).Select(f => Row(f.Form, f.Menu, "Other", null, false))).ToList();
    }

    /// <summary>
    /// Setting 0 = inherit (individual row removed), 1 = grant, 2 = deny. Only the NUA_ACCESS row of NFA_USER_AUTHORISATION is changed.
    /// Returns the re-read authorisation list (same shape as <see cref="AuthorisationsAsync"/>) so the caller can show – and prove – what was saved.
    /// </summary>
    public async Task<IReadOnlyList<UserAuthorisationDto>> SaveAuthorisationsAsync(CurrentUser by, long userId, IReadOnlyList<UserAuthorisationItem> items, CancellationToken ct)
    {
        var user = await GetAsync(userId, ct);
        EnsureActive(user);
        var known = (await db.QueryAsync("SELECT NFA_FORM_NAME FROM NFA_FORMS WHERE ISNULL(NFA_FORM_ACTIVE, 1) = 1", r => r.Str("NFA_FORM_NAME"), ct: ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = items.Where(i => !known.Contains(i.Form) && MenuCatalog.Find(i.Form) is null).Select(i => i.Form).ToList();
        if (unknown.Count > 0) throw new BadRequestException($"Unknown form(s): {string.Join(", ", unknown)}");
        if (items.FirstOrDefault(i => i.Setting != 0 && !known.Contains(i.Form)) is { } missing)
            throw new BusinessRuleException($"'{MenuCatalog.Find(missing.Form)?.Label}' is not registered in NFA_FORMS yet. Please run the database script 'NFA DB Change SQL6.sql' and try again.");
        if (items.Any(i => i.Setting is < 0 or > 2)) throw new BadRequestException("Setting must be 0 (inherit), 1 (grant) or 2 (deny).");
        if (userId == by.UserId && items.Any(i => i.Setting == PermissionRules.No && i.Form.Equals(Forms.Users, StringComparison.OrdinalIgnoreCase)))
            throw new BusinessRuleException("You cannot deny yourself access to User Maintenance.");

        int cleared = 0, granted = 0, denied = 0;
        await db.InTransactionAsync(async s =>
        {
            // Satisfy any audit trigger on NFA_USER_AUTHORISATION that reads SESSION_CONTEXT('nfa_user') (same as the routing writes).
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @U", new { U = by.UserName }, ct: ct);
            foreach (var i in items.DistinctBy(i => i.Form, StringComparer.OrdinalIgnoreCase))
            {
                // Store NUA_FORM_ID as the NFA_FORM_CODE (FK to NFA_FORMS); match any legacy row keyed by the form name too, so it is updated in place.
                var code = await s.ExecuteScalarAsync("SELECT TOP(1) NFA_FORM_CODE FROM NFA_FORMS WHERE NFA_FORM_NAME = @Form", new { Form = i.Form }, ct: ct);
                var formKey = code is null ? i.Form : Convert.ToString(code);
                var p = new { Id = userId, Key = formKey, Name = i.Form, Access = i.Setting };
                if (i.Setting == 0)
                {
                    cleared += await s.ExecuteAsync("DELETE FROM NFA_USER_AUTHORISATION WHERE NUA_USER_ID = @Id AND NUA_FORM_ID IN (@Key, @Name) AND NUA_ACCESS_TYPE = 'NUA_ACCESS'", p, ct: ct);
                    continue;
                }
                var n = await s.ExecuteAsync("UPDATE NFA_USER_AUTHORISATION SET NUA_ACCESS = @Access, NUA_FORM_ID = @Key WHERE NUA_USER_ID = @Id AND NUA_FORM_ID IN (@Key, @Name) AND NUA_ACCESS_TYPE = 'NUA_ACCESS'", p, ct: ct);
                if (n == 0)
                    n = await s.ExecuteAsync("INSERT INTO NFA_USER_AUTHORISATION (NUA_USER_ID, NUA_FORM_ID, NUA_ACCESS_TYPE, NUA_ACCESS) VALUES (@Id, @Key, 'NUA_ACCESS', @Access)", p, ct: ct);
                if (i.Setting == PermissionRules.Yes) granted += n; else denied += n;
            }
            return true;
        }, ct: ct);
        logger.LogInformation("Authorisations of user {Id} changed by {By}: {Granted} granted, {Denied} denied, {Cleared} reverted to inherit", userId, by.UserId, granted, denied, cleared);
        return await AuthorisationsAsync(userId, ct);
    }

    /// <summary>Approver flags (NUM_SME_INITIATOR, NUM_SME_FLAG, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR) for the Authorisations screen. 1 = yes, 2 = no.</summary>
    public async Task<ApproverFlagsDto> GetApproverFlagsAsync(long userId, CancellationToken ct)
    {
        var dto = await db.QueryFirstOrDefaultAsync(
            "SELECT ISNULL(NUM_SME_INITIATOR,2) A, ISNULL(NUM_SME_FLAG,2) B, ISNULL(NUM_UNIT_UNIVERSAL_APVR,2) C, ISNULL(NUM_UNIVERSAL_APVR,2) D, ISNULL(TRY_CONVERT(int, NUM_USER_TYPE), 0) T, NUM_SUPER_USER S " +
            "FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id",
            r => new ApproverFlagsDto(r.Int("A"), r.Int("B"), r.Int("C"), r.Int("D"), r.Int("T"), r.Int("S")), new { Id = userId }, ct: ct);
        return dto ?? throw new NotFoundException("User not found.");
    }

    public async Task<ApproverFlagsDto> SaveApproverFlagsAsync(CurrentUser by, long userId, ApproverFlagsDto flags, CancellationToken ct)
    {
        var current = await GetAsync(userId, ct);
        static int N(int v) => v == PermissionRules.Yes ? PermissionRules.Yes : PermissionRules.No; // normalise to 1 / 2
        EnsureNotOwnFlags(by, userId, (N(flags.SmeInitiator), N(flags.SmeFlag), N(flags.UnitUniversalApprover), N(flags.UniversalApprover)),
            (N(current.SmeInitiator), N(current.SmeFlag), N(current.UnitUniversalApprover), N(current.UniversalApprover)));
        // null (older app versions do not send them) = keep
        int type = flags.UserType ?? current.UserType, super = flags.SuperUser is { } wanted ? N(wanted) : current.SuperUser;
        EnsureMayAssignAdmin(by, type, current.UserType);
        EnsureMayAssignSuperUser(by, super, current.SuperUser);
        await ValidateUserTypeAsync(type, current.UserType, ct);
        var p = new { Id = userId, Type = type, Super = super, A = N(flags.SmeInitiator), B = N(flags.SmeFlag), C = N(flags.UnitUniversalApprover), D = N(flags.UniversalApprover), By = by.UserName };
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @By", new { By = by.UserName }, ct: ct);
            await s.ExecuteAsync(
                "UPDATE NFA_USER_MASTER SET NUM_SME_INITIATOR = @A, NUM_SME_FLAG = @B, NUM_UNIT_UNIVERSAL_APVR = @C, NUM_UNIVERSAL_APVR = @D, NUM_USER_TYPE = @Type, NUM_SUPER_USER = @Super, " +
                "CH_USER = @By, CH_DATE = GETDATE() " +
                "WHERE NUM_USER_ID = @Id", p, ct: ct);
            return true;
        }, ct: ct);
        logger.LogInformation("Approver flags of user {Id} changed by {By}", userId, by.UserId);
        return await GetApproverFlagsAsync(userId, ct);
    }

    public async Task SetCredentialAsync(CurrentUser by, long userId, SetCredentialRequest request, CancellationToken ct)
    {
        // Whoever sets a password can sign in as that person and approve in that name.
        if (by.UserType != app.Value.AdminUserType) throw new ForbiddenException("Only an ADMIN user can set a saved credential.");
        await GetAsync(userId, ct);
        // Encrypted inside SQL Server by dbo.NFA_SP_USER_CRED_SET (ENCRYPTBYKEY); the password is never logged or stored in clear text.
        await credentials.SetAsync(userId, request.UserName.Trim(), request.Password, by.UserName, ct);
        await sessions.RevokeAllAsync(userId, ct);
        logger.LogWarning("Saved credential of user {Id} set by {By}", userId, by.UserId);
    }

    // ---------------------------------------------------------------- validation

    private static void EnsureActive(UserMasterDto user)
    {
        if (user.Active != PermissionRules.Yes)
            throw new BusinessRuleException("Authorisation is not available for inactive users. Set the user to Active first.");
    }

    private static object Rs(long? v) => v is > 0 ? v.Value : DBNull.Value;

    /// <summary>Release Strategy ID is optional; when given it must be an existing, active release strategy (NFA_ROUTING.NR_CODE, NR_ACTIVE = 1).</summary>
    private async Task ValidateReleaseStrategyAsync(long? id, CancellationToken ct)
    {
        if (id is null or 0) return;
        if (id < 0) throw new BadRequestException("Release Strategy ID must be a positive number.");
        var rows = await db.QueryAsync("SELECT NR_ACTIVE, COUNT(1) N FROM NFA_ROUTING WHERE NR_CODE = @Id GROUP BY NR_ACTIVE",
            r => (Active: r.Int("NR_ACTIVE"), N: r.Int("N")), new { Id = id }, ct: ct);
        if (rows.Count == 0) throw new BadRequestException($"Release Strategy ID {id} not found. Please check and try again.");
        if (!rows.Any(x => x.Active == PermissionRules.Yes)) throw new BadRequestException($"Release Strategy ID {id} is not active. Please select an active release strategy.");
    }

    /// <summary>New assignments need an active designation; an unchanged (already assigned) inactive designation is kept.</summary>
    private async Task ValidateDesignationAsync(int designation, int? currentDesignation, CancellationToken ct)
    {
        var active = await db.ExecuteScalarAsync("SELECT ISNULL(ND_ACTIVE, 1) FROM NFA_DESIGNATION WHERE ND_CODE = @C", new { C = designation }, ct: ct);
        if (active is null or DBNull) throw new BadRequestException("Designation not found.");
        if (Convert.ToInt32(active) != PermissionRules.Yes && designation != currentDesignation)
            throw new BadRequestException("The selected designation is inactive and cannot be assigned. Please select an active designation.");
    }

    internal const string OneLine = "Only one line is allowed for a user. Please select one line of the user's operating unit.";

    /// <summary>At most one line, of the user's OU; inactive lines are refused unless already assigned to the user.</summary>
    private async Task<List<int>> ValidateLinesAsync(IReadOnlyCollection<int>? lineIds, int ouId, IReadOnlyCollection<int> current, CancellationToken ct)
    {
        var ids = (lineIds ?? []).Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return ids;
        if (ids.Count > 1) throw new BadRequestException(OneLine);
        var p = new DbParams();
        var inList = p.AddList("L", ids);
        var rows = await db.QueryAsync($"SELECT NLM_CODE, NLM_OU, NLM_ACTIVE, NLM_DESC FROM NFA_LINE_MASTER WHERE NLM_CODE IN ({inList})",
            r => (Code: r.Int("NLM_CODE"), Ou: r.Int("NLM_OU"), Active: r.Int("NLM_ACTIVE"), Desc: r.Str("NLM_DESC")), p, ct: ct);
        if (rows.Count != ids.Count) throw new BadRequestException("One or more selected lines were not found.");
        var otherOu = rows.Where(x => x.Ou != ouId).Select(x => x.Desc).ToList();
        if (otherOu.Count > 0) throw new BadRequestException($"Line(s) {string.Join(", ", otherOu)} do not belong to the user's operating unit.");
        var inactive = rows.Where(x => x.Active != PermissionRules.Yes && !current.Contains(x.Code)).Select(x => x.Desc).ToList();
        if (inactive.Count > 0) throw new BadRequestException($"Line(s) {string.Join(", ", inactive)} are inactive and cannot be assigned.");
        return ids;
    }

    /// <summary>Groups must exist; inactive groups cannot be newly assigned.</summary>
    private async Task<List<int>> ValidateGroupsAsync(IReadOnlyCollection<int>? groupIds, IReadOnlyCollection<int> current, CancellationToken ct)
    {
        var ids = (groupIds ?? []).Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return ids;
        var p = new DbParams();
        var inList = p.AddList("G", ids);
        var rows = await db.QueryAsync($"SELECT NG_CODE, NG_NAME, NG_ACTIVE FROM NFA_GROUP WHERE NG_CODE IN ({inList})",
            r => (Code: r.Int("NG_CODE"), Name: r.Str("NG_NAME"), Active: r.Int("NG_ACTIVE")), p, ct: ct);
        if (rows.Count != ids.Count) throw new BadRequestException("One or more selected groups were not found.");
        var inactive = rows.Where(x => x.Active != PermissionRules.Yes && !current.Contains(x.Code)).Select(x => x.Name).ToList();
        if (inactive.Count > 0) throw new BadRequestException($"Group(s) {string.Join(", ", inactive)} are inactive and cannot be assigned.");
        return ids;
    }

    private async Task<int?> MdmGroupCodeAsync(CancellationToken ct)
    {
        var v = await db.ExecuteScalarAsync("SELECT NG_CODE FROM NFA_GROUP WHERE NG_NAME = 'MDM'", ct: ct);
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    internal static async Task SaveLinesAsync(IDbSession s, CurrentUser by, long userId, IReadOnlyCollection<int> lines, CancellationToken ct)
    {
        var current = (await s.QueryAsync("SELECT NUL_LINE_CODE FROM NFA_USER_LINES WITH (UPDLOCK) WHERE NUL_USER_ID = @U", r => r.Int("NUL_LINE_CODE"), new { U = userId }, ct: ct)).ToHashSet();
        foreach (var x in current.Where(c => !lines.Contains(c)))
            await s.ExecuteAsync("DELETE FROM NFA_USER_LINES WHERE NUL_USER_ID = @U AND NUL_LINE_CODE = @L", new { U = userId, L = x }, ct: ct);
        foreach (var x in lines.Where(l => !current.Contains(l)))
            await s.ExecuteAsync("INSERT INTO NFA_USER_LINES (NUL_USER_ID, NUL_LINE_CODE, CR_DATE, CR_USER) VALUES (@U, @L, GETDATE(), @By)", new { U = userId, L = x, By = by.UserName }, ct: ct);
        // NUM_LINES (compared with NFA_LINE_MASTER after an HR4U sync) always equals NFA_USER_LINES.
        await s.ExecuteAsync("UPDATE NFA_USER_MASTER SET NUM_LINES = @Codes WHERE NUM_USER_ID = @U",
            new { Codes = lines.Count == 0 ? null : string.Join(",", lines.OrderBy(l => l)), U = userId }, ct: ct);
    }

    private static async Task SaveGroupsAsync(IDbSession s, CurrentUser by, long userId, IReadOnlyCollection<int> groups, CancellationToken ct)
    {
        var current = (await s.QueryAsync("SELECT NUG_GROUP_CODE FROM NFA_USER_GROUP WITH (UPDLOCK) WHERE NUG_USER_ID = @U", r => r.Int("NUG_GROUP_CODE"), new { U = userId }, ct: ct)).ToHashSet();
        foreach (var x in current.Where(c => !groups.Contains(c)))
            await s.ExecuteAsync("DELETE FROM NFA_USER_GROUP WHERE NUG_USER_ID = @U AND NUG_GROUP_CODE = @G", new { U = userId, G = x }, ct: ct);
        foreach (var x in groups.Where(g => !current.Contains(g)))
            await s.ExecuteAsync("INSERT INTO NFA_USER_GROUP (NUG_USER_ID, NUG_GROUP_CODE, CR_DATE, CR_USER) VALUES (@U, @G, GETDATE(), @By)", new { U = userId, G = x, By = by.UserName }, ct: ct);
    }

    private static void ValidateFlags(UserMasterRequest r)
    {
        int[] flags = [r.Active, r.SmeInitiator, r.SmeFlag, r.UnitUniversalApprover, r.UniversalApprover];
        if (flags.Any(f => f is not (1 or 2))) throw new BadRequestException("Flag values must be 1 (Yes/Active) or 2 (No/Inactive).");
    }

    private static IReadOnlyList<int> Ids(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).ToList();

    private static UserMasterDto Map(System.Data.Common.DbDataReader r) => new(
        r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_WITHOUT_DOMAIN"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_MAIL"),
        r.Int("NUM_USER_BUSINESS"), r.Int("NUM_USER_OU"), r.Int("NUM_USER_PRG"), r.Int("NUM_USER_TYPE"), r.Int("NUM_USER_ACTIVE"),
        r.Int("NUM_SME_INITIATOR"), r.Int("NUM_SME_FLAG"), r.Int("NUM_UNIT_UNIVERSAL_APVR"), r.Int("NUM_UNIVERSAL_APVR"), r.Int("NUM_DESIGNATION"),
        r.Date("CR_DATE"), r.Str("CR_USER"), r.Date("CH_DATE"), r.Str("CH_USER"), r.Str("NB_DESC"), r.Str("NOU_OU_DESC"), r.Str("DEP_NAME"),
        r.Str("NUT_DESC"), r.Str("ND_DESC"), r.Str("USERST"), r.Int("HAS_CRED") > 0,
        r["NUM_RELEASE_STRATEGY_ID"] is DBNull or null ? null : Convert.ToInt64(r["NUM_RELEASE_STRATEGY_ID"]),
        r.Int("ND_ACTIVE") == PermissionRules.Yes, Ids(r.Str("LINE_IDS")), r.Str("LINE_NAMES"), Ids(r.Str("GROUP_IDS")), r.Str("GROUP_NAMES"), r.Int("NUM_SUPER_USER"));
}
