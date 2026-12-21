using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// User groups (Module 3): groups, members (a user can be in several groups) and form allocation per group.
/// Members inherit the group's forms through <see cref="PermissionRules"/>; an individual denial on the user still wins.
/// Built-in groups (MDM) cannot be renamed or disabled.
/// </summary>
public sealed class GroupAdminService(IDbExecutor db, ILogger<GroupAdminService> logger) : IGroupAdminService
{
    public async Task<IReadOnlyList<GroupDto>> ListAsync(CancellationToken ct)
    {
        var restricted = await db.QueryAsync("SELECT NFR_GROUP_CODE, NFR_FORM_ID FROM NFA_FORM_GROUP_RESTRICTION",
            r => (Group: r.Int("NFR_GROUP_CODE"), Form: r.Str("NFR_FORM_ID")), ct: ct);
        return await db.QueryAsync(
            "SELECT G.NG_CODE, G.NG_NAME, ISNULL(G.NG_DESC, '') NG_DESC, G.NG_ACTIVE, G.NG_SYSTEM, " +
            "(SELECT COUNT(1) FROM NFA_USER_GROUP U WHERE U.NUG_GROUP_CODE = G.NG_CODE) MEMBERS, " +
            "(SELECT COUNT(1) FROM NFA_GROUP_AUTHORISATION A WHERE A.NGA_GROUP_CODE = G.NG_CODE AND A.NGA_ACCESS = 1) FORMS " +
            "FROM NFA_GROUP G ORDER BY G.NG_SYSTEM, G.NG_NAME",
            r => new GroupDto(r.Int("NG_CODE"), r.Str("NG_NAME"), r.Str("NG_DESC"), r.Int("NG_ACTIVE"), r.Int("NG_SYSTEM") == 1, r.Int("MEMBERS"), r.Int("FORMS"),
                restricted.Where(x => x.Group == r.Int("NG_CODE")).Select(x => x.Form).ToList()), ct: ct);
    }

    public async Task<GroupDto> CreateAsync(CurrentUser by, GroupRequest r, CancellationToken ct)
    {
        var name = await ValidateAsync(r, null, ct);
        var code = Convert.ToInt32(await db.ExecuteScalarAsync(
            "INSERT INTO NFA_GROUP (NG_NAME, NG_DESC, NG_ACTIVE, NG_SYSTEM, CR_DATE, CR_USER) OUTPUT inserted.NG_CODE VALUES (@N, @D, @A, 2, GETDATE(), @By)",
            new { N = name, D = r.Description?.Trim(), A = r.Active, By = by.UserName }, ct: ct));
        logger.LogInformation("Group {Code} ({Name}) created by {By}", code, name, by.UserId);
        return (await ListAsync(ct)).First(g => g.Code == code);
    }

    public async Task<GroupDto> UpdateAsync(CurrentUser by, int code, GroupRequest r, CancellationToken ct)
    {
        var g = await GetAsync(code, ct);
        var name = await ValidateAsync(r, code, ct);
        if (g.System && (!string.Equals(name, g.Name, StringComparison.Ordinal) || r.Active != 1))
            throw new BusinessRuleException($"{g.Name} is a built-in group: it cannot be renamed or disabled.");
        await db.ExecuteAsync("UPDATE NFA_GROUP SET NG_NAME = @N, NG_DESC = @D, NG_ACTIVE = @A, CH_DATE = GETDATE(), CH_USER = @By WHERE NG_CODE = @C",
            new { N = name, D = r.Description?.Trim(), A = r.Active, By = by.UserName, C = code }, ct: ct);
        logger.LogInformation("Group {Code} updated by {By}", code, by.UserId);
        return (await ListAsync(ct)).First(x => x.Code == code);
    }

    public async Task<IReadOnlyList<GroupMemberDto>> MembersAsync(int code, CancellationToken ct)
    {
        await GetAsync(code, ct);
        return await db.QueryAsync(
            "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, U.NUM_USER_MAIL, IIF(U.NUM_USER_ACTIVE = 1, 'Active', 'Inactive') ST " +
            "FROM NFA_USER_GROUP G JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = G.NUG_USER_ID WHERE G.NUG_GROUP_CODE = @C ORDER BY U.NUM_USER_NAME",
            r => new GroupMemberDto(r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_MAIL"), r.Str("ST")),
            new { C = code }, ct: ct);
    }

    /// <summary>Replaces the member list. The current administrator cannot remove themself from MDM (they would lose this screen).</summary>
    public async Task SetMembersAsync(CurrentUser by, int code, IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        var g = await GetAsync(code, ct);
        var ids = userIds.Where(i => i > 0).Distinct().ToList();
        if (g.System && g.Name == "MDM" && !ids.Contains(by.UserId))
            throw new BusinessRuleException("You cannot remove yourself from the MDM group. Ask another MDM member to do it.");
        if (g.System && ids.Count == 0) throw new BusinessRuleException($"The {g.Name} group must keep at least one member.");

        await db.InTransactionAsync(async s =>
        {
            if (ids.Count > 0)
            {
                var p = new DbParams();
                var inList = p.AddList("U", ids);
                var found = Convert.ToInt32(await s.ExecuteScalarAsync($"SELECT COUNT(1) FROM NFA_USER_MASTER WHERE NUM_USER_ID IN ({inList})", p, ct: ct) ?? 0);
                if (found != ids.Count) throw new BadRequestException("One or more selected users were not found.");
            }
            var current = (await s.QueryAsync("SELECT NUG_USER_ID FROM NFA_USER_GROUP WITH (UPDLOCK) WHERE NUG_GROUP_CODE = @C", r => r.Long("NUG_USER_ID"), new { C = code }, ct: ct)).ToHashSet();
            foreach (var removed in current.Where(u => !ids.Contains(u)))
                await s.ExecuteAsync("DELETE FROM NFA_USER_GROUP WHERE NUG_GROUP_CODE = @C AND NUG_USER_ID = @U", new { C = code, U = removed }, ct: ct);
            foreach (var added in ids.Where(u => !current.Contains(u)))
                await s.ExecuteAsync("INSERT INTO NFA_USER_GROUP (NUG_USER_ID, NUG_GROUP_CODE, CR_DATE, CR_USER) VALUES (@U, @C, GETDATE(), @By)",
                    new { U = added, C = code, By = by.UserName }, ct: ct);
            return true;
        }, ct: ct);
        logger.LogInformation("Members of group {Code} set ({Count}) by {By}", code, ids.Count, by.UserId);
    }

    public async Task<IReadOnlyList<GroupFormDto>> FormsAsync(int code, CancellationToken ct)
    {
        await GetAsync(code, ct);
        return await db.QueryAsync(
            "SELECT F.NFA_FORM_NAME, F.NFA_MENU_NAME, ISNULL(F.NFA_FORM_DESCRIPTION, '') NFA_FORM_DESCRIPTION, " +
            "IIF(EXISTS (SELECT 1 FROM NFA_GROUP_AUTHORISATION A WHERE A.NGA_GROUP_CODE = @C AND A.NGA_FORM_ID = F.NFA_FORM_NAME AND A.NGA_ACCESS = 1), 1, 0) GRANTED, " +
            "IIF(EXISTS (SELECT 1 FROM NFA_FORM_GROUP_RESTRICTION R WHERE R.NFR_GROUP_CODE = @C AND R.NFR_FORM_ID = F.NFA_FORM_NAME), 1, 0) RESTRICTED " +
            "FROM NFA_FORMS F WHERE ISNULL(F.NFA_FORM_ACTIVE, 1) = 1 ORDER BY F.NFA_MENU_NAME",
            r => new GroupFormDto(r.Str("NFA_FORM_NAME"), r.Str("NFA_MENU_NAME"), r.Str("NFA_FORM_DESCRIPTION"), r.Int("GRANTED") == 1, r.Int("RESTRICTED") == 1),
            new { C = code }, ct: ct);
    }

    public async Task SetFormsAsync(CurrentUser by, int code, IReadOnlyCollection<string> forms, CancellationToken ct)
    {
        await GetAsync(code, ct);
        var wanted = forms.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var known = (await db.QueryAsync("SELECT NFA_FORM_NAME FROM NFA_FORMS WHERE ISNULL(NFA_FORM_ACTIVE, 1) = 1", r => r.Str("NFA_FORM_NAME"), ct: ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = wanted.Where(f => !known.Contains(f)).ToList();
        if (unknown.Count > 0) throw new BadRequestException($"Unknown form(s): {string.Join(", ", unknown)}");

        await db.InTransactionAsync(async s =>
        {
            var current = (await s.QueryAsync("SELECT NGA_FORM_ID FROM NFA_GROUP_AUTHORISATION WITH (UPDLOCK) WHERE NGA_GROUP_CODE = @C AND NGA_ACCESS = 1",
                r => r.Str("NGA_FORM_ID"), new { C = code }, ct: ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in current.Where(f => !wanted.Contains(f, StringComparer.OrdinalIgnoreCase)))
                await s.ExecuteAsync("DELETE FROM NFA_GROUP_AUTHORISATION WHERE NGA_GROUP_CODE = @C AND NGA_FORM_ID = @F", new { C = code, F = f }, ct: ct);
            foreach (var f in wanted.Where(f => !current.Contains(f)))
            {
                var n = await s.ExecuteAsync("UPDATE NFA_GROUP_AUTHORISATION SET NGA_ACCESS = 1 WHERE NGA_GROUP_CODE = @C AND NGA_FORM_ID = @F", new { C = code, F = f }, ct: ct);
                if (n == 0)
                    await s.ExecuteAsync("INSERT INTO NFA_GROUP_AUTHORISATION (NGA_GROUP_CODE, NGA_FORM_ID, NGA_ACCESS, CR_DATE, CR_USER) VALUES (@C, @F, 1, GETDATE(), @By)",
                        new { C = code, F = f, By = by.UserName }, ct: ct);
            }
            return true;
        }, ct: ct);
        logger.LogInformation("Forms of group {Code} set ({Count}) by {By}", code, wanted.Count, by.UserId);
    }

    private async Task<GroupDto> GetAsync(int code, CancellationToken ct) =>
        (await ListAsync(ct)).FirstOrDefault(g => g.Code == code) ?? throw new NotFoundException("Group not found.");

    private async Task<string> ValidateAsync(GroupRequest r, int? code, CancellationToken ct)
    {
        var name = (r.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new BadRequestException("Please enter the group name.");
        if (r.Active is not (1 or 2)) throw new BadRequestException("Active must be 1 (Active) or 2 (Inactive).");
        var dup = Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_GROUP WHERE NG_NAME = @N AND (@C IS NULL OR NG_CODE <> @C)",
            new DbParams().Add("N", name).Add("C", code, System.Data.DbType.Int32), ct: ct) ?? 0);
        if (dup > 0) throw new ConflictException($"A group named '{name}' already exists.");
        return name;
    }
}
