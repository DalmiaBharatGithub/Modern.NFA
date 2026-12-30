using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>Operating Unit access per user (ACCESS_MGMT_TABLE) – Rules 5, 7, 9 and the Administration access of MDM users (Rule 11).</summary>
public sealed class AccessAdminService(IDbExecutor db, IUserDirectory directory, IOptions<ApplicationOptions> app, ILogger<AccessAdminService> logger) : IAccessAdminService
{
    public async Task<UserAccessDto> GetAsync(long userId, CancellationToken ct)
    {
        var user = await db.QueryFirstOrDefaultAsync(
            "SELECT U.NUM_USER_NAME, CASE WHEN U.NUM_SUPER_USER = 1 THEN @Admin ELSE ISNULL(U.NUM_USER_TYPE, 0) END NUM_USER_TYPE, ISNULL(U.NUM_UNIVERSAL_APVR, 0) UA, " +
            "ISNULL((SELECT TOP(1) O.NOU_OU_DESC FROM NFA_OPERATING_UNITS O WHERE O.NOU_CODE = TRY_CONVERT(int, U.NUM_USER_OU)), '') OU FROM NFA_USER_MASTER U WHERE U.NUM_USER_ID = @Id",
            r => new { Name = r.Str("NUM_USER_NAME"), Type = r.Int("NUM_USER_TYPE"), Universal = PermissionRules.FlagOn(r.Int("UA")), Ou = r.Str("OU") }, new { Id = userId, Admin = app.Value.AdminUserType }, ct: ct)
            ?? throw new NotFoundException("User not found.");
        var facts = await directory.AccessFactsAsync(userId, ct);
        var entries = await db.QueryAsync(
            "SELECT A.*, ISNULL((SELECT TOP(1) O.NOU_OU_DESC FROM NFA_OPERATING_UNITS O WHERE O.NOU_CODE = A.AMT_OU), CONCAT('Unit ', A.AMT_OU)) OU_NAME " +
            "FROM ACCESS_MGMT_TABLE A WHERE A.AMT_USER_ID = @Id ORDER BY OU_NAME",
            r => new AccessEntryDto(r.Int("AMT_OU"), r.Str("OU_NAME"), r.Int("AMT_SCOPE"), r.Int("AMT_DASHBOARD"), r.Int("AMT_FIND_NFA"), r.Int("AMT_REPORT"),
                r.Int("AMT_ACTIVITY_LOG"), r.Int("AMT_ADMIN_ACCESS"), r.Int("AMT_ACTIVE")), new { Id = userId }, ct: ct);
        return new UserAccessDto(userId, user.Name, user.Ou, user.Type == app.Value.AdminUserType || user.Universal, facts.IsMdm, entries);
    }

    /// <summary>Replaces the entries of the user: one row per Operating Unit; units that are no longer listed are removed.</summary>
    public async Task<UserAccessDto> SaveAsync(CurrentUser by, long userId, IReadOnlyList<AccessEntryItem> entries, CancellationToken ct)
    {
        var before = await GetAsync(userId, ct);
        if (entries.GroupBy(e => e.OuId).Any(g => g.Count() > 1)) throw new BadRequestException("Each operating unit can be listed only once.");

        if (userId == by.UserId && by.UserType != app.Value.AdminUserType)
            throw new ForbiddenException("You cannot change your own operating unit access. Ask another administrator to do it.");

        // Only an ADMIN decides who gets Administration access, otherwise an MDM user could pass it on.
        static bool Granted(int admin, int active) => admin == PermissionRules.Yes && active == PermissionRules.Yes;
        if (by.UserType != app.Value.AdminUserType)
        {
            var had = before.Entries.Where(e => Granted(e.AdminAccess, e.Active)).Select(e => e.OuId).ToHashSet();
            if (!had.SetEquals(entries.Where(e => Granted(e.AdminAccess, e.Active)).Select(e => e.OuId)))
                throw new ForbiddenException("Only an ADMIN user can change the Administration access.");
        }
        else if (entries.Any(e => e.AdminAccess == PermissionRules.Yes) && !before.Mdm)
            throw new BusinessRuleException("Administration access is only for members of the MDM group. Add the user to the MDM group first.");

        await db.InTransactionAsync(async s =>
        {
            foreach (var gone in before.Entries.Where(b => entries.All(e => e.OuId != b.OuId)))
                await s.ExecuteAsync("DELETE FROM ACCESS_MGMT_TABLE WHERE AMT_USER_ID = @U AND AMT_OU = @O", new { U = userId, O = gone.OuId }, ct: ct);
            foreach (var e in entries)
            {
                var p = new { U = userId, O = e.OuId, S = e.Scope, D = e.Dashboard, F = e.FindNfa, R = e.Report, L = e.ActivityLog, M = e.AdminAccess, A = e.Active, By = by.UserName };
                var n = await s.ExecuteAsync(
                    "UPDATE ACCESS_MGMT_TABLE SET AMT_SCOPE = @S, AMT_DASHBOARD = @D, AMT_FIND_NFA = @F, AMT_REPORT = @R, AMT_ACTIVITY_LOG = @L, AMT_ADMIN_ACCESS = @M, AMT_ACTIVE = @A, " +
                    "CH_DATE = GETDATE(), CH_USER = @By WHERE AMT_USER_ID = @U AND AMT_OU = @O", p, ct: ct);
                if (n > 0) continue;
                n = await s.ExecuteAsync(
                    "INSERT INTO ACCESS_MGMT_TABLE (AMT_USER_ID, AMT_OU, AMT_SCOPE, AMT_DASHBOARD, AMT_FIND_NFA, AMT_REPORT, AMT_ACTIVITY_LOG, AMT_ADMIN_ACCESS, AMT_ACTIVE, CR_USER) " +
                    "SELECT TOP(1) @U, NOU_CODE, @S, @D, @F, @R, @L, @M, @A, @By FROM NFA_OPERATING_UNITS WHERE NOU_CODE = @O", p, ct: ct);
                if (n == 0) throw new BadRequestException($"Operating unit {e.OuId} was not found.");
            }
            return true;
        }, ct: ct);
        logger.LogInformation("Operating unit access of user {Id} saved by {By}: {Count} unit(s)", userId, by.UserId, entries.Count);
        return await GetAsync(userId, ct);
    }
}
