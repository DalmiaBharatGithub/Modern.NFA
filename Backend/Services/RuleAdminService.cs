using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Rule Management (NFA_RULE_MASTER, NFA_RULE_ITEM, NFA_RULE_USER). Every rule shows all menus, submenus and buttons of NFA Approval (<see cref="MenuCatalog"/>).
/// Built-in rules 1-4, 10 and 11 can contain any entry; rules 5-9 limit documents or one page, so only those pages can be selected
/// (<see cref="RuleCodes.Selectable"/>). Rules 5-11 (NRM_LOCKED = 1) are changed by an ADMIN user only and apply to everybody.
/// Rules 1-4, 12, 13 (MDM users) and custom rules are given to user types (NFA_RULE_USER_TYPE) and to single users (NFA_RULE_USER); NRU_EXCLUDED = 1 takes a rule of the
/// user type away from one user. They are evaluated at every access (<see cref="UserDirectory"/>), so they follow each change of a user, also one from HR4U.
/// Administration and Master Maintenance: only an ADMIN user puts them into a rule or assigns users to such a rule.
/// </summary>
public sealed class RuleAdminService(IDbExecutor db, IUserDirectory directory, IOptions<ApplicationOptions> app, ILogger<RuleAdminService> logger) : IRuleAdminService
{
    private const string Submenu = "SUBMENU";
    private static readonly string[] AssignableSystemRules = [RuleCodes.DefaultPermissions, RuleCodes.NfaApproval, RuleCodes.SmeInitiator, RuleCodes.SmeReview, RuleCodes.UnitMdm, RuleCodes.UniversalMdm];
    private static bool IsAssignable(string type, string code) => type == "CUSTOM" || AssignableSystemRules.Contains(code);

    public async Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct)
    {
        // MENU rows (whole menu, saved by an earlier version) are shown as the submenus of that menu.
        var items = await db.QueryAsync(
            "SELECT DISTINCT I.NRI_RULE_ID, CASE WHEN I.NRI_COMPONENT = 'MENU' THEN F.NFA_FORM_NAME ELSE I.NRI_TARGET END TARGET " +
            "FROM NFA_RULE_ITEM I LEFT JOIN NFA_FORMS F ON I.NRI_COMPONENT = 'MENU' AND F.NFA_MAIN_MENU_ID = TRY_CONVERT(bigint, I.NRI_TARGET) AND ISNULL(F.NFA_FORM_ACTIVE, 1) = 1 " +
            "WHERE I.NRI_COMPONENT <> 'MENU' OR F.NFA_FORM_NAME IS NOT NULL",
            r => (Rule: r.Int("NRI_RULE_ID"), Target: r.Str("TARGET")), ct: ct);
        var byRule = items.ToLookup(x => x.Rule, x => x.Target == RuleCodes.SmeButton ? ApprovalButtons.Sme : x.Target);
        var types = (await db.QueryAsync("SELECT NRT_RULE_ID, NRT_USER_TYPE FROM NFA_RULE_USER_TYPE", r => (Rule: r.Int("NRT_RULE_ID"), Type: r.Int("NRT_USER_TYPE")), ct: ct)).ToLookup(x => x.Rule, x => x.Type);
        return await db.QueryAsync(
            "SELECT M.NRM_ID, M.NRM_CODE, M.NRM_NAME, ISNULL(M.NRM_DESC, '') NRM_DESC, M.NRM_TYPE, M.NRM_LOCKED, M.NRM_ACTIVE, " +
            "(SELECT COUNT(1) FROM NFA_RULE_USER U WHERE U.NRU_RULE_ID = M.NRM_ID AND U.NRU_EXCLUDED <> 1) USERS FROM NFA_RULE_MASTER M " +
            "ORDER BY CASE M.NRM_TYPE WHEN 'SYSTEM' THEN 0 ELSE 1 END, CASE M.NRM_TYPE WHEN 'SYSTEM' THEN M.NRM_CODE ELSE M.NRM_NAME END",
            r =>
            {
                var code = r.Str("NRM_CODE");
                var selectable = r.Str("NRM_TYPE") == "CUSTOM" ? null : RuleCodes.Selectable(code);
                return new RuleDto(r.Int("NRM_ID"), code, r.Str("NRM_NAME"), r.Str("NRM_DESC"), r.Str("NRM_TYPE"), r.Int("NRM_LOCKED") == 1, r.Int("NRM_ACTIVE"),
                    selectable is not { Count: <= 1 }, r.Int("USERS"), Shown(code, byRule[r.Int("NRM_ID")]), selectable, IsAssignable(r.Str("NRM_TYPE"), code), types[r.Int("NRM_ID")].ToList());
            }, ct: ct);
    }

    /// <summary>Entries of a rule in menu order. Rule 2 without a button means "all buttons", so they are shown as selected.</summary>
    private static List<RuleItemDto> Shown(string code, IEnumerable<string> targets)
    {
        var set = targets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0 && RuleCodes.DefaultItems.TryGetValue(code, out var def)) set.UnionWith(def);
        if (code == RuleCodes.NfaApproval && !set.Any(ApprovalButtons.Is)) set.UnionWith(ApprovalButtons.All.Select(b => b.Form).Where(b => b != ApprovalButtons.Sme));
        return MenuCatalog.Entries.Where(e => set.Contains(e.Form)).Select(Item).ToList();
    }

    private static RuleItemDto Item(MenuEntry e) => new(Submenu, e.Form, e.Label, e.Parent, e.Button, MenuCatalog.IsProtected(e.Form));

    public Task<RuleCatalogDto> CatalogAsync(CancellationToken ct) =>
        Task.FromResult(new RuleCatalogDto(MenuCatalog.Menus.Select(m => new RuleMenuDto(m.Key, m.Label, m.Entries.Select(Item).ToList())).ToList()));

    public async Task<RuleDto> CreateAsync(CurrentUser by, RuleRequest r, CancellationToken ct)
    {
        var name = await ValidateNameAsync(r.Name, 0, ct);
        var items = ValidateItems(by, r.Items, null, []);
        var id = await db.InTransactionAsync(async s =>
        {
            var newId = Convert.ToInt32(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_RULE_MASTER (NRM_CODE, NRM_NAME, NRM_DESC, NRM_TYPE, NRM_LOCKED, NRM_ACTIVE, CR_USER) VALUES (LEFT(CONVERT(VARCHAR(36), NEWID()), 20), @N, @D, 'CUSTOM', 2, @A, @By); " +
                "SELECT CAST(SCOPE_IDENTITY() AS INT)", new { N = name, D = r.Description?.Trim(), A = r.Active, By = by.UserName }, ct: ct));
            await s.ExecuteAsync("UPDATE NFA_RULE_MASTER SET NRM_CODE = CONCAT('CUSTOM_', NRM_ID) WHERE NRM_ID = @Id", new { Id = newId }, ct: ct);
            await SaveItemsAsync(s, newId, items, ct);
            await SaveUserTypesAsync(s, by, newId, r.UserTypes ?? [], ct);
            return newId;
        }, ct: ct);
        logger.LogInformation("Rule {Id} ({Name}) created by {By}", id, name, by.UserId);
        return await GetAsync(id, ct);
    }

    public async Task<RuleDto> UpdateAsync(CurrentUser by, int id, RuleRequest r, CancellationToken ct)
    {
        var rule = await GetAsync(id, ct);
        if ((rule.Locked || RuleCodes.IsMdm(rule.Code)) && by.UserType != app.Value.AdminUserType) throw new ForbiddenException($"Only an ADMIN user can change the rule '{rule.Name}'.");
        var name = await ValidateNameAsync(r.Name, id, ct);
        var items = rule.ItemsEditable ? ValidateItems(by, r.Items, rule.Selectable, rule.Items) : null;
        var types = rule.Assignable && r.UserTypes is not null && !r.UserTypes.ToHashSet().SetEquals(rule.UserTypes ?? []) ? r.UserTypes : null;
        if (types is not null && by.UserType != app.Value.AdminUserType && (rule.Items.Any(i => i.Protected) || (items ?? []).Any(MenuCatalog.IsProtected)))
            throw new ForbiddenException($"The rule '{rule.Name}' gives access to Administration or Master Maintenance. Only an ADMIN user can change its user types.");
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("UPDATE NFA_RULE_MASTER SET NRM_NAME = @N, NRM_DESC = @D, NRM_ACTIVE = @A, CH_DATE = GETDATE(), CH_USER = @By WHERE NRM_ID = @Id",
                new { N = name, D = r.Description?.Trim(), A = r.Active, By = by.UserName, Id = id }, ct: ct);
            if (items is not null) await SaveItemsAsync(s, id, items, ct);
            if (types is not null) await SaveUserTypesAsync(s, by, id, types, ct);
            return true;
        }, ct: ct);
        logger.LogWarning("Rule {Code} ({Name}) updated by {By}: active {Old} -> {Active}", rule.Code, name, by.UserId, rule.Active, r.Active);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(CurrentUser by, int id, CancellationToken ct)
    {
        var rule = await GetAsync(id, ct);
        if (rule.Type != "CUSTOM") throw new BusinessRuleException("Built-in rules cannot be deleted.");
        await db.ExecuteAsync("DELETE FROM NFA_RULE_MASTER WHERE NRM_ID = @Id AND NRM_TYPE = 'CUSTOM'", new { Id = id }, ct: ct);   // items and users: ON DELETE CASCADE
        logger.LogInformation("Rule {Id} ({Name}) deleted by {By}", id, rule.Name, by.UserId);
    }

    public async Task<IReadOnlyList<GroupMemberDto>> UsersAsync(int id, CancellationToken ct)
    {
        await GetAsync(id, ct);
        return await db.QueryAsync(
            "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, U.NUM_USER_MAIL, IIF(U.NUM_USER_ACTIVE = 1, 'Active', 'Inactive') ST " +
            "FROM NFA_RULE_USER R JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = R.NRU_USER_ID WHERE R.NRU_RULE_ID = @Id AND R.NRU_EXCLUDED <> 1 ORDER BY U.NUM_USER_NAME",
            r => new GroupMemberDto(r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_MAIL"), r.Str("ST")), new { Id = id }, ct: ct);
    }

    public async Task<IReadOnlyList<string>> SetUsersAsync(CurrentUser by, int id, IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        var rule = await GetAsync(id, ct);
        if (!rule.Assignable) throw new BusinessRuleException("Rules 5 to 11 apply to everybody; rules 1 to 4, 12, 13 and custom rules are given to users.");
        if ((RuleCodes.IsMdm(rule.Code) || rule.Items.Any(i => i.Protected)) && by.UserType != app.Value.AdminUserType)
            throw new ForbiddenException($"The rule '{rule.Name}' gives access to Administration or Master Maintenance. Only an ADMIN user can change its users.");
        var ids = userIds.Where(i => i > 0).Distinct().ToList();
        await db.InTransactionAsync(async s =>
        {
            var current = (await s.QueryAsync("SELECT NRU_USER_ID FROM NFA_RULE_USER WITH (UPDLOCK) WHERE NRU_RULE_ID = @Id AND NRU_EXCLUDED <> 1", r => r.Long("NRU_USER_ID"), new { Id = id }, ct: ct)).ToHashSet();
            foreach (var u in current.Where(u => !ids.Contains(u)))
                await s.ExecuteAsync("DELETE FROM NFA_RULE_USER WHERE NRU_RULE_ID = @Id AND NRU_USER_ID = @U", new { Id = id, U = u }, ct: ct);
            foreach (var u in ids.Where(u => !current.Contains(u)))
            {
                if (!await SetRowAsync(s, by, id, u, PermissionRules.No, ct)) throw new BadRequestException("One or more selected users were not found.");
            }
            return true;
        }, ct: ct);
        logger.LogInformation("Users of rule {Id} set ({Count}) by {By}", id, ids.Count, by.UserId);

        // An individual "Deny" is stronger than a rule; name the users for whom the rule has no (full) effect.
        return await db.QueryAsync(
            "SELECT DISTINCT U.NUM_USER_NAME FROM NFA_RULE_USER R JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = R.NRU_USER_ID JOIN NFA_RULE_ITEM I ON I.NRI_RULE_ID = R.NRU_RULE_ID " +
            "JOIN NFA_FORMS F ON (I.NRI_COMPONENT = 'SUBMENU' AND F.NFA_FORM_NAME = I.NRI_TARGET) OR (I.NRI_COMPONENT = 'MENU' AND F.NFA_MAIN_MENU_ID = TRY_CONVERT(bigint, I.NRI_TARGET)) " +
            "JOIN NFA_USER_AUTHORISATION A ON A.NUA_USER_ID = R.NRU_USER_ID AND A.NUA_ACCESS_TYPE = 'NUA_ACCESS' AND A.NUA_ACCESS = 2 " +
            "AND (CAST(A.NUA_FORM_ID AS VARCHAR(100)) = F.NFA_FORM_NAME OR CAST(A.NUA_FORM_ID AS VARCHAR(100)) = CAST(F.NFA_FORM_CODE AS VARCHAR(20))) " +
            "WHERE R.NRU_RULE_ID = @Id AND R.NRU_EXCLUDED <> 1 ORDER BY U.NUM_USER_NAME", r => r.Str("NUM_USER_NAME"), new { Id = id }, ct: ct);
    }

    /// <summary>One row of NFA_RULE_USER per user and rule: excluded 2 = given, 1 = taken away although it comes with the user type.</summary>
    private static async Task<bool> SetRowAsync(IDbSession s, CurrentUser by, int ruleId, long userId, int excluded, CancellationToken ct)
    {
        var p = new { Id = ruleId, U = userId, X = excluded, By = by.UserName };
        return await s.ExecuteAsync("UPDATE NFA_RULE_USER SET NRU_EXCLUDED = @X, CR_DATE = GETDATE(), CR_USER = @By WHERE NRU_RULE_ID = @Id AND NRU_USER_ID = @U", p, ct: ct) > 0
            || await s.ExecuteAsync("INSERT INTO NFA_RULE_USER (NRU_USER_ID, NRU_RULE_ID, NRU_EXCLUDED, CR_USER) SELECT NUM_USER_ID, @Id, @X, @By FROM NFA_USER_MASTER WHERE NUM_USER_ID = @U", p, ct: ct) > 0;
    }

    public async Task<IReadOnlyList<UserRuleDto>> UserRulesAsync(long userId, CancellationToken ct)
    {
        var user = await db.QueryFirstOrDefaultAsync(
            "SELECT CASE WHEN U.NUM_SUPER_USER = 1 THEN @Admin ELSE ISNULL(TRY_CONVERT(int, U.NUM_USER_TYPE), 0) END T, U.NUM_SUPER_USER, ISNULL(U.NUM_SME_INITIATOR, 2) SI, ISNULL(U.NUM_SME_FLAG, 2) SF, " +
            "ISNULL((SELECT TOP(1) X.NUT_DESC FROM NFA_USER_TYPE X WHERE X.NUT_CODE = U.NUM_USER_TYPE), '') TYPE_NAME, " +
            "CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @Id AND F.NFA_APPROVER_LEVEL > 0) " +
            "  OR EXISTS (SELECT 1 FROM NFA_ROUTING R WHERE R.NR_ACTIVE = 1 AND TRY_CONVERT(bigint, R.NR_APPROVER_ID) = @Id) THEN 1 ELSE 0 END APV FROM NFA_USER_MASTER U WHERE U.NUM_USER_ID = @Id",
            r => new { Type = r.Int("T"), Super = r.Int("NUM_SUPER_USER") == PermissionRules.Yes, SmeInitiator = PermissionRules.FlagOn(r.Int("SI")), Sme = PermissionRules.FlagOn(r.Int("SF")), TypeName = r.Str("TYPE_NAME"), Approver = r.Int("APV") == 1 },
            new { Id = userId, Admin = app.Value.AdminUserType }, ct: ct) ?? throw new NotFoundException("User not found.");
        var own = (await db.QueryAsync("SELECT NRU_RULE_ID, NRU_EXCLUDED FROM NFA_RULE_USER WHERE NRU_USER_ID = @Id", r => (Rule: r.Int("NRU_RULE_ID"), Excluded: r.Int("NRU_EXCLUDED") == PermissionRules.Yes), new { Id = userId }, ct: ct))
            .ToDictionary(x => x.Rule, x => x.Excluded);
        var typeName = user.Super ? "Super User" : $"User type {user.TypeName}";
        return (await ListAsync(ct)).Where(r => r.Active == PermissionRules.Yes).Select(r =>
        {
            if (!r.Assignable) return new UserRuleDto(r.Id, r.Code, r.Name, r.Description, r.Type, true, "All users", false, "Applies to everybody");
            var byType = (r.UserTypes ?? []).Contains(user.Type);
            bool given = own.TryGetValue(r.Id, out var excluded) && !excluded;
            var (role, note) = r.Code switch
            {
                RuleCodes.NfaApproval when user.Approver => ("Release strategy or NFA", "The user is an approver in a release strategy or an NFA"),
                RuleCodes.SmeInitiator when user.SmeInitiator => ("SME Initiator = Yes", "Set SME Initiator to No to remove it"),
                RuleCodes.SmeReview when user.Sme => ("SME = Yes", "Set SME to No to remove it"),
                _ => (string.Empty, string.Empty),
            };
            if (role.Length > 0) return new UserRuleDto(r.Id, r.Code, r.Name, r.Description, r.Type, true, role, false, note);
            var source = given ? "This user" : byType && !excluded ? typeName : string.Empty;
            return new UserRuleDto(r.Id, r.Code, r.Name, r.Description, r.Type, source.Length > 0, source, true, byType && excluded ? $"Removed for this user; {typeName} has it" : string.Empty);
        }).ToList();
    }

    public async Task<IReadOnlyList<UserRuleDto>> SetUserRuleAsync(CurrentUser by, long userId, int ruleId, bool applied, CancellationToken ct)
    {
        var rule = (await UserRulesAsync(userId, ct)).FirstOrDefault(r => r.Id == ruleId) ?? throw new NotFoundException("Rule not found, or it is inactive.");
        if (!rule.CanChange) throw new BusinessRuleException($"'{rule.Name}' cannot be changed here: {rule.Note}.");
        var isAdmin = by.UserType == app.Value.AdminUserType;
        if (!isAdmin && userId == by.UserId) throw new ForbiddenException("You cannot change your own rules. Ask another administrator to do it.");
        var def = await GetAsync(ruleId, ct);
        if (!isAdmin && (RuleCodes.IsMdm(def.Code) || def.Items.Any(i => i.Protected))) throw new ForbiddenException($"The rule '{rule.Name}' gives access to Administration or Master Maintenance. Only an ADMIN user can change its users.");
        var type = (await directory.FindByIdAsync(userId, ct) ?? throw new BusinessRuleException("Rules are available for active users only.")).UserType;
        var byType = (def.UserTypes ?? []).Contains(type);
        await db.InTransactionAsync(async s =>
        {
            // What the user type gives needs no own row; the row only says what is different for this user.
            if (applied == byType) await s.ExecuteAsync("DELETE FROM NFA_RULE_USER WHERE NRU_RULE_ID = @Id AND NRU_USER_ID = @U", new { Id = ruleId, U = userId }, ct: ct);
            else await SetRowAsync(s, by, ruleId, userId, applied ? PermissionRules.No : PermissionRules.Yes, ct);
            return true;
        }, ct: ct);
        logger.LogWarning("Rule {Rule} {Action} for user {Id} by {By}", rule.Code, applied ? "added" : "removed", userId, by.UserId);
        return await UserRulesAsync(userId, ct);
    }

    /// <summary>Every active user with the rules in force: by default (user type, or role such as approver) or allocated by an administrator. Rules 5-11 apply to everybody and are not repeated.</summary>
    public async Task<RuleAllocationsDto> AllocationsAsync(CancellationToken ct)
    {
        var admin = app.Value.AdminUserType;
        var rules = (await ListAsync(ct)).Where(r => r.Active == PermissionRules.Yes && r.Assignable).ToList();
        var users = await db.QueryAsync(
            "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, U.NUM_USER_MAIL, ISNULL(O.NOU_OU_DESC, '') OU, ISNULL(D.DEP_NAME, '') DEP, ISNULL(TRY_CONVERT(int, U.NUM_USER_TYPE), 0) T, U.NUM_SUPER_USER, " +
            "ISNULL(U.NUM_SME_INITIATOR, 2) SI, ISNULL(U.NUM_SME_FLAG, 2) SF FROM NFA_USER_MASTER U LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = TRY_CONVERT(int, U.NUM_USER_OU) " +
            "LEFT JOIN NFA_V_DEPARTMENT D ON D.DEP_CODE = TRY_CONVERT(bigint, U.NUM_USER_PRG) WHERE U.NUM_USER_ACTIVE = 1 ORDER BY U.NUM_USER_NAME, U.NUM_USER_ID",
            r => new { Id = r.Long("NUM_USER_ID"), Code = r.Long("NUM_USER_CODE"), Name = r.Str("NUM_USER_NAME"), Mail = r.Str("NUM_USER_MAIL"), Ou = r.Str("OU"), Dep = r.Str("DEP"), Type = r.Int("T"),
                Super = r.Int("NUM_SUPER_USER") == PermissionRules.Yes, SmeInitiator = PermissionRules.FlagOn(r.Int("SI")), Sme = PermissionRules.FlagOn(r.Int("SF")) }, ct: ct);
        var types = (await db.QueryAsync("SELECT NUT_CODE, NUT_DESC FROM NFA_USER_TYPE", r => (Code: r.Int("NUT_CODE"), Name: r.Str("NUT_DESC")), ct: ct)).GroupBy(t => t.Code).ToDictionary(g => g.Key, g => g.First().Name);
        var own = (await db.QueryAsync("SELECT NRU_RULE_ID, NRU_USER_ID, NRU_EXCLUDED, CR_USER, CR_DATE FROM NFA_RULE_USER",
            r => (Key: (Rule: r.Int("NRU_RULE_ID"), User: r.Long("NRU_USER_ID")), Excluded: r.Int("NRU_EXCLUDED") == PermissionRules.Yes, By: r.Str("CR_USER"), On: r.Date("CR_DATE")), ct: ct))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First());
        var approvers = (await db.QueryAsync("SELECT DISTINCT NFA_APPROVER_ID ID FROM NFA_FOR_APPROVAL WHERE NFA_APPROVER_LEVEL > 0 UNION SELECT TRY_CONVERT(bigint, NR_APPROVER_ID) FROM NFA_ROUTING WHERE NR_ACTIVE = 1",
            r => r.IsDBNull(0) ? 0L : r.Long("ID"), ct: ct)).ToHashSet();

        var rows = new List<RuleAllocationDto>();
        foreach (var u in users)
        {
            var type = u.Super ? admin : u.Type;
            var typeName = types.GetValueOrDefault(u.Type, string.Empty);
            void Add(int rule, bool byAdmin, string detail) => rows.Add(new RuleAllocationDto(u.Id, u.Code, u.Name, u.Mail, u.Ou, u.Dep, u.Super ? $"{typeName} (Super User)" : typeName, rule, byAdmin, detail));
            if (type == admin) Add(0, u.Super, u.Super ? "Super User = Yes" : $"User type {typeName}");
            foreach (var r in rules)
            {
                var row = own.TryGetValue((r.Id, u.Id), out var x) ? x : default;
                var given = row.Key.User != 0 && !row.Excluded;
                if (given) Add(r.Id, true, $"Given to this user{(row.By.Length > 0 ? $" by {row.By}" : "")}{(row.On is { } on ? $" on {on.ToString("dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture)}" : "")}");
                else if (r.Code == RuleCodes.NfaApproval && approvers.Contains(u.Id)) Add(r.Id, false, "Approver in a release strategy or an NFA");
                else if (r.Code == RuleCodes.SmeInitiator && u.SmeInitiator) Add(r.Id, false, "SME Initiator = Yes");
                else if (r.Code == RuleCodes.SmeReview && u.Sme) Add(r.Id, false, "SME = Yes");
                else if ((r.UserTypes ?? []).Contains(type) && row.Key.User == 0) Add(r.Id, false, $"User type {(u.Super ? "Super User" : typeName)}");
            }
        }
        string Options(RuleDto r)
        {
            var set = r.Items.Select(i => i.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return string.Join("; ", MenuCatalog.Menus.Select(m => (m.Label, In: m.Entries.Where(e => set.Contains(e.Form)).Select(e => e.Label).ToList())).Where(m => m.In.Count > 0).Select(m => m.In.Count == 1 && m.In[0] == m.Label ? m.Label : $"{m.Label}: {string.Join(", ", m.In)}"));
        }
        var list = rules.Select(r => new RuleOptionsDto(r.Id, r.Type == "CUSTOM" ? r.Name : $"Rule {r.Code[^2..].TrimStart('0')} - {r.Name}", Options(r))).ToList();
        list.Insert(0, new RuleOptionsDto(0, "Administrator", "Every menu, submenu and button, all operating units"));
        return new RuleAllocationsDto(list, rows);
    }

    private async Task<RuleDto> GetAsync(int id, CancellationToken ct) =>
        (await ListAsync(ct)).FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("Rule not found.");

    private async Task<string> ValidateNameAsync(string? value, int id, CancellationToken ct)
    {
        var name = (value ?? string.Empty).Trim();
        if (name.Length == 0) throw new BadRequestException("Please enter the rule name.");
        var dup = Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_RULE_MASTER WHERE NRM_NAME = @N AND NRM_ID <> @Id", new { N = name, Id = id }, ct: ct) ?? 0);
        if (dup > 0) throw new ConflictException($"A rule named '{name}' already exists.");
        return name;
    }

    private List<string> ValidateItems(CurrentUser by, IEnumerable<RuleItemRequest> items, IReadOnlyList<string>? selectable, IReadOnlyList<RuleItemDto> before)
    {
        var result = new List<string>();
        foreach (var target in items.Select(i => i.Target.Trim() == RuleCodes.SmeButton ? ApprovalButtons.Sme : i.Target.Trim()))
        {
            var entry = MenuCatalog.Find(target) ?? throw new BadRequestException($"'{target}' is not a menu, submenu or button of this application.");
            if (selectable is not null && !selectable.Contains(entry.Form, StringComparer.OrdinalIgnoreCase)) throw new BadRequestException($"'{entry.Label}' has no effect in this rule and cannot be selected.");
            if (!result.Contains(entry.Form)) result.Add(entry.Form);
        }
        if (result.Count == 0) throw new BadRequestException("Please select at least one menu, submenu or button.");

        // Otherwise an MDM user could give himself Administration or Master Maintenance through a rule.
        static IEnumerable<string> Guarded(IEnumerable<string> forms) => forms.Where(MenuCatalog.IsProtected);
        if (by.UserType != app.Value.AdminUserType && !Guarded(result).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(Guarded(before.Select(i => i.Target))))
            throw new ForbiddenException("Only an ADMIN user can add or remove Administration and Master Maintenance entries in a rule.");
        return result;
    }

    private static async Task SaveUserTypesAsync(IDbSession s, CurrentUser by, int id, IEnumerable<int> types, CancellationToken ct)
    {
        await s.ExecuteAsync("DELETE FROM NFA_RULE_USER_TYPE WHERE NRT_RULE_ID = @Id", new { Id = id }, ct: ct);
        foreach (var t in types.Distinct())
            if (await s.ExecuteAsync("INSERT INTO NFA_RULE_USER_TYPE (NRT_RULE_ID, NRT_USER_TYPE, CR_USER) SELECT @Id, NUT_CODE, @By FROM NFA_USER_TYPE WHERE NUT_CODE = @T", new { Id = id, T = t, By = by.UserName }, ct: ct) == 0)
                throw new BadRequestException("One or more selected user types were not found.");
    }

    private static async Task SaveItemsAsync(IDbSession s, int id, IEnumerable<string> items, CancellationToken ct)
    {
        await s.ExecuteAsync("DELETE FROM NFA_RULE_ITEM WHERE NRI_RULE_ID = @Id", new { Id = id }, ct: ct);
        foreach (var target in items)
            await s.ExecuteAsync("INSERT INTO NFA_RULE_ITEM (NRI_RULE_ID, NRI_COMPONENT, NRI_TARGET) VALUES (@Id, @C, @T)", new { Id = id, C = Submenu, T = target }, ct: ct);
    }
}
