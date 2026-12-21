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
public sealed class UserAdminService(IDbExecutor db, ICredentialStore credentials, IUserDirectory directory, ILogger<UserAdminService> logger) : IUserAdminService
{
    private const string ListSql =
        "SELECT A.NUM_USER_ID, A.NUM_USER_CODE, A.NUM_USER_WITHOUT_DOMAIN, A.NUM_USER_NAME, A.NUM_USER_MAIL, A.NUM_USER_BUSINESS, A.NUM_USER_OU, A.NUM_USER_PRG, " +
        "A.NUM_USER_TYPE, A.NUM_USER_ACTIVE, ISNULL(A.NUM_SME_INITIATOR,2) NUM_SME_INITIATOR, ISNULL(A.NUM_SME_FLAG,2) NUM_SME_FLAG, " +
        "ISNULL(A.NUM_UNIT_UNIVERSAL_APVR,2) NUM_UNIT_UNIVERSAL_APVR, ISNULL(A.NUM_UNIVERSAL_APVR,2) NUM_UNIVERSAL_APVR, ISNULL(A.NUM_DESIGNATION,0) NUM_DESIGNATION, " +
        "A.NUM_RELEASE_STRATEGY_ID, A.CR_DATE, A.CR_USER, A.CH_DATE, A.CH_USER, B.NB_DESC, C.NOU_OU_DESC, D.NPG_DESC, E.NUT_DESC, ISNULL(F.ND_DESC,'') ND_DESC, " +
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
        "JOIN NFA_BUSINESS B ON (TRY_CONVERT(bigint, A.NUM_USER_BUSINESS) = TRY_CONVERT(bigint, B.NB_CODE) OR CAST(A.NUM_USER_BUSINESS AS NVARCHAR(50)) = CAST(B.NB_CODE AS NVARCHAR(50))) " +
        "JOIN NFA_OPERATING_UNITS C ON (TRY_CONVERT(bigint, A.NUM_USER_OU) = TRY_CONVERT(bigint, C.NOU_CODE) OR CAST(A.NUM_USER_OU AS NVARCHAR(50)) = CAST(C.NOU_CODE AS NVARCHAR(50))) " +
        "JOIN (SELECT NPG_CODE, MIN(NPG_DESC) NPG_DESC FROM NFA_PR_GROUP GROUP BY NPG_CODE) D ON (TRY_CONVERT(bigint, A.NUM_USER_PRG) = TRY_CONVERT(bigint, D.NPG_CODE) OR CAST(A.NUM_USER_PRG AS NVARCHAR(50)) = CAST(D.NPG_CODE AS NVARCHAR(50))) " +
        "JOIN NFA_USER_TYPE E ON (TRY_CONVERT(bigint, A.NUM_USER_TYPE) = TRY_CONVERT(bigint, E.NUT_CODE) OR CAST(A.NUM_USER_TYPE AS NVARCHAR(50)) = CAST(E.NUT_CODE AS NVARCHAR(50))) " +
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
        await ValidateDesignationAsync(r.Designation, currentDesignation: null, ct);
        await ValidateReleaseStrategyAsync(r.ReleaseStrategyId, ct);
        var lines = await ValidateLinesAsync(r.LineIds, r.OuId, current: [], ct);
        var groups = await ValidateGroupsAsync(r.GroupIds, current: [], ct);

        var login = r.UserName!.Trim();
        var email = r.Email!.Trim();
        var id = await db.InTransactionAsync(async s =>
        {
            var dup = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_USER_MASTER WITH (UPDLOCK, HOLDLOCK) WHERE NUM_USER_WITHOUT_DOMAIN = @Login OR NUM_USER_MAIL = @Mail OR NUM_USER_CODE = @Code",
                new { Login = login, Mail = email, Code = r.UserCode }, ct: ct) ?? 0);
            if (dup > 0) throw new ConflictException("A user with the same user name, e-mail or employee code already exists.");

            var newId = Convert.ToInt64(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_USER_MASTER (NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, " +
                "NUM_USER_TYPE, NUM_USER_ACTIVE, NUM_SME_INITIATOR, NUM_SME_FLAG, CR_DATE, CR_USER, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR, NUM_DESIGNATION, NUM_RELEASE_STRATEGY_ID) " +
                "OUTPUT inserted.NUM_USER_ID VALUES (@Code, @Login, @Name, @Mail, @Bus, @Ou, @Prg, @Type, @Active, @SmeInit, @SmeFlag, GETDATE(), @By, @Uu, @Ua, @Desg, @Rs)",
                new DbParams().Add("Code", r.UserCode).Add("Login", login).Add("Name", r.Name!.Trim().ToUpperInvariant()).Add("Mail", email)
                    .Add("Bus", r.BusinessId).Add("Ou", r.OuId).Add("Prg", r.PrgId).Add("Type", r.UserType).Add("Active", r.Active)
                    .Add("SmeInit", r.SmeInitiator).Add("SmeFlag", r.SmeFlag).Add("By", by.UserName.ToUpperInvariant())
                    .Add("Uu", r.UnitUniversalApprover).Add("Ua", r.UniversalApprover).Add("Desg", r.Designation).Add("Rs", Rs(r.ReleaseStrategyId)), ct: ct));
            await SaveLinesAsync(s, by, newId, lines, ct);
            await SaveGroupsAsync(s, by, newId, groups, ct);
            return newId;
        }, ct: ct);
        logger.LogInformation("User {Id} ({Login}) created by {By}", id, login, by.UserId);
        return await GetAsync(id, ct);
    }

    public async Task<UserMasterDto> UpdateAsync(CurrentUser by, long userId, UserMasterRequest r, CancellationToken ct)
    {
        if (r.UserType <= 0) throw new BadRequestException("Please select the user type.");
        if (r.Designation <= 0) throw new BadRequestException("Please select the designation.");
        ValidateFlags(r);
        var current = await GetAsync(userId, ct);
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

        await db.InTransactionAsync(async s =>
        {
            // Identity / organisation fields stay as created (maintained from the employee master).
            var n = await s.ExecuteAsync(
                "UPDATE NFA_USER_MASTER SET NUM_USER_TYPE = @Type, NUM_USER_ACTIVE = @Active, NUM_SME_INITIATOR = @SmeInit, NUM_SME_FLAG = @SmeFlag, " +
                "NUM_UNIT_UNIVERSAL_APVR = @Uu, NUM_UNIVERSAL_APVR = @Ua, NUM_DESIGNATION = @Desg, NUM_RELEASE_STRATEGY_ID = @Rs, " +
                "CH_USER = @By, CH_DATE = GETDATE() WHERE NUM_USER_ID = @Id",
                new DbParams().Add("Type", r.UserType).Add("Active", r.Active).Add("SmeInit", r.SmeInitiator).Add("SmeFlag", r.SmeFlag)
                    .Add("Uu", r.UnitUniversalApprover).Add("Ua", r.UniversalApprover).Add("Desg", r.Designation)
                    .Add("Rs", Rs(r.ReleaseStrategyId)).Add("By", by.UserName).Add("Id", userId), ct: ct);
            if (n == 0) throw new NotFoundException("User not found.");
            if (lines is not null) await SaveLinesAsync(s, by, userId, lines, ct);
            if (groups is not null) await SaveGroupsAsync(s, by, userId, groups, ct);
            return true;
        }, ct: ct);
        logger.LogInformation("User {Id} updated by {By}", userId, by.UserId);
        return await GetAsync(userId, ct);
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
            "SELECT F.NFA_FORM_NAME, F.NFA_MENU_NAME, ISNULL(F.NFA_FORM_DESCRIPTION, '') NFA_FORM_DESCRIPTION, " +
            "ISNULL((SELECT STRING_AGG(G.NG_NAME, ', ') FROM NFA_GROUP_AUTHORISATION A JOIN NFA_USER_GROUP U ON U.NUG_GROUP_CODE = A.NGA_GROUP_CODE " +
            "  JOIN NFA_GROUP G ON G.NG_CODE = A.NGA_GROUP_CODE WHERE U.NUG_USER_ID = @Id AND A.NGA_FORM_ID = F.NFA_FORM_NAME AND A.NGA_ACCESS = 1 AND G.NG_ACTIVE = 1), '') FROM_GROUPS, " +
            "(SELECT STRING_AGG(G.NG_NAME, ', ') FROM NFA_FORM_GROUP_RESTRICTION R JOIN NFA_GROUP G ON G.NG_CODE = R.NFR_GROUP_CODE WHERE R.NFR_FORM_ID = F.NFA_FORM_NAME) RESTRICTED_TO " +
            "FROM NFA_FORMS F WHERE ISNULL(F.NFA_FORM_ACTIVE, 1) = 1 ORDER BY F.NFA_MENU_NAME",
            r => (Form: r.Str("NFA_FORM_NAME"), Menu: r.Str("NFA_MENU_NAME"), Desc: r.Str("NFA_FORM_DESCRIPTION"),
                  Groups: r.Str("FROM_GROUPS"), Restricted: r.StrOrNull("RESTRICTED_TO")),
            new { Id = userId }, ct: ct);
        if (forms.Count == 0) throw new NotFoundException("Menus not found or not yet registered. Please contact your administrator.");

        return forms.Select(f => new UserAuthorisationDto(
            f.Form, f.Menu, f.Desc,
            facts.Individual.TryGetValue((f.Form, PermissionRules.AccessType), out var v) ? v : 0,
            f.Groups.Split(", ", StringSplitOptions.RemoveEmptyEntries), f.Restricted,
            PermissionRules.CanAccess(facts, f.Form), PermissionRules.Explain(facts, f.Form))).ToList();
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
        var unknown = items.Where(i => !known.Contains(i.Form)).Select(i => i.Form).ToList();
        if (unknown.Count > 0) throw new BadRequestException($"Unknown form(s): {string.Join(", ", unknown)}");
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
            "SELECT ISNULL(NUM_SME_INITIATOR,2) A, ISNULL(NUM_SME_FLAG,2) B, ISNULL(NUM_UNIT_UNIVERSAL_APVR,2) C, ISNULL(NUM_UNIVERSAL_APVR,2) D " +
            "FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id",
            r => new ApproverFlagsDto(r.Int("A"), r.Int("B"), r.Int("C"), r.Int("D")), new { Id = userId }, ct: ct);
        return dto ?? throw new NotFoundException("User not found.");
    }

    public async Task<ApproverFlagsDto> SaveApproverFlagsAsync(CurrentUser by, long userId, ApproverFlagsDto flags, CancellationToken ct)
    {
        await GetAsync(userId, ct);
        static int N(int v) => v == PermissionRules.Yes ? PermissionRules.Yes : PermissionRules.No; // normalise to 1 / 2
        var p = new { Id = userId, A = N(flags.SmeInitiator), B = N(flags.SmeFlag), C = N(flags.UnitUniversalApprover), D = N(flags.UniversalApprover), By = by.UserName };
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @By", new { By = by.UserName }, ct: ct);
            await s.ExecuteAsync(
                "UPDATE NFA_USER_MASTER SET NUM_SME_INITIATOR = @A, NUM_SME_FLAG = @B, NUM_UNIT_UNIVERSAL_APVR = @C, NUM_UNIVERSAL_APVR = @D " +
                "WHERE NUM_USER_ID = @Id", p, ct: ct);
            return true;
        }, ct: ct);
        logger.LogInformation("Approver flags of user {Id} changed by {By}", userId, by.UserId);
        return await GetApproverFlagsAsync(userId, ct);
    }

    public async Task SetCredentialAsync(CurrentUser by, long userId, SetCredentialRequest request, CancellationToken ct)
    {
        await GetAsync(userId, ct);
        // Encrypted inside SQL Server by dbo.NFA_SP_USER_CRED_SET (ENCRYPTBYKEY); the password is never logged or stored in clear text.
        await credentials.SetAsync(userId, request.UserName.Trim(), request.Password, by.UserName, ct);
        logger.LogInformation("Saved credential of user {Id} set by {By}", userId, by.UserId);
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

    /// <summary>Lines must belong to the user's OU; inactive lines are refused unless already assigned to the user.</summary>
    private async Task<List<int>> ValidateLinesAsync(IReadOnlyCollection<int>? lineIds, int ouId, IReadOnlyCollection<int> current, CancellationToken ct)
    {
        var ids = (lineIds ?? []).Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return ids;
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

    private static async Task SaveLinesAsync(IDbSession s, CurrentUser by, long userId, IReadOnlyCollection<int> lines, CancellationToken ct)
    {
        var current = (await s.QueryAsync("SELECT NUL_LINE_CODE FROM NFA_USER_LINES WITH (UPDLOCK) WHERE NUL_USER_ID = @U", r => r.Int("NUL_LINE_CODE"), new { U = userId }, ct: ct)).ToHashSet();
        foreach (var x in current.Where(c => !lines.Contains(c)))
            await s.ExecuteAsync("DELETE FROM NFA_USER_LINES WHERE NUL_USER_ID = @U AND NUL_LINE_CODE = @L", new { U = userId, L = x }, ct: ct);
        foreach (var x in lines.Where(l => !current.Contains(l)))
            await s.ExecuteAsync("INSERT INTO NFA_USER_LINES (NUL_USER_ID, NUL_LINE_CODE, CR_DATE, CR_USER) VALUES (@U, @L, GETDATE(), @By)", new { U = userId, L = x, By = by.UserName }, ct: ct);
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
        r.Date("CR_DATE"), r.Str("CR_USER"), r.Date("CH_DATE"), r.Str("CH_USER"), r.Str("NB_DESC"), r.Str("NOU_OU_DESC"), r.Str("NPG_DESC"),
        r.Str("NUT_DESC"), r.Str("ND_DESC"), r.Str("USERST"), r.Int("HAS_CRED") > 0,
        r["NUM_RELEASE_STRATEGY_ID"] is DBNull or null ? null : Convert.ToInt64(r["NUM_RELEASE_STRATEGY_ID"]),
        r.Int("ND_ACTIVE") == PermissionRules.Yes, Ids(r.Str("LINE_IDS")), r.Str("LINE_NAMES"), Ids(r.Str("GROUP_IDS")), r.Str("GROUP_NAMES"));
}
