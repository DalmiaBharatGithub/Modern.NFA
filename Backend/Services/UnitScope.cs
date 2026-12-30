using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>The one operating unit an MDM user maintains.</summary>
public sealed record UnitLimit(int OuId, string Name);

/// <summary>
/// Operating unit limit of Rule 12 (Unit MDM): the user maintains only the own unit (NFA_USER_MASTER.NUM_USER_OU). Rule 13, user type Admin and Super User have no limit.
/// The controllers of Administration and Master Maintenance call it, so the limit does not depend on the website.
/// </summary>
public sealed class UnitScope(IDbExecutor db, ICurrentUserAccessor current, IOptions<ApplicationOptions> app)
{
    private (bool Known, UnitLimit? Limit) _limit;   // one request

    /// <returns>null = all units.</returns>
    public async Task<UnitLimit?> LimitAsync(CancellationToken ct)
    {
        if (_limit.Known) return _limit.Limit;
        const string has = "EXISTS (SELECT 1 FROM NFA_RULE_MASTER M WHERE M.NRM_ACTIVE = 1 AND M.NRM_CODE = '";
        var limit = await db.QueryFirstOrDefaultAsync(
            "SELECT ISNULL(TRY_CONVERT(int, U.NUM_USER_OU), 0) OU, ISNULL(O.NOU_OU_DESC, '') OU_NAME FROM NFA_USER_MASTER U LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = TRY_CONVERT(int, U.NUM_USER_OU) " +
            "WHERE U.NUM_USER_ID = @Uid AND ISNULL(U.NUM_SUPER_USER, 2) <> 1 AND ISNULL(TRY_CONVERT(int, U.NUM_USER_TYPE), 0) <> @Admin " +
            $"AND {has}{RuleCodes.UnitMdm}' AND {UserDirectory.AssignedSql}) AND NOT {has}{RuleCodes.UniversalMdm}' AND {UserDirectory.AssignedSql})",
            // Without an own unit the user can maintain nothing: -1 is never the code of a unit.
            r => new UnitLimit(r.Int("OU") is > 0 and var ou ? ou : -1, r.Str("OU_NAME")), new { Uid = current.User.UserId, Admin = app.Value.AdminUserType }, ct: ct);
        _limit = (true, limit);
        return limit;
    }

    /// <summary>User type Admin or Super User.</summary>
    public async Task<bool> IsAdministratorAsync(CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid AND NUM_USER_ACTIVE = 1 AND (NUM_SUPER_USER = 1 OR TRY_CONVERT(int, NUM_USER_TYPE) = @Admin)",
            new { Uid = current.User.UserId, Admin = app.Value.AdminUserType }, ct: ct) ?? 0) > 0;

    /// <summary>Changes of approvers in NFAs that exist already are left to the administrator.</summary>
    public async Task EnsureAdministratorAsync(CancellationToken ct)
    {
        if (!await IsAdministratorAsync(ct)) throw new ForbiddenException("Only an administrator can change the approvers of an NFA that was created already.");
    }

    /// <summary>Units of Switch Approver. null = all (administrator, Rule 13); Rule 12 = the own unit; other users = the own unit and the units of Operating Unit access.</summary>
    public async Task<IReadOnlySet<int>?> UnitsAsync(CancellationToken ct)
    {
        if (await LimitAsync(ct) is { } l) return new HashSet<int> { l.OuId };
        if (await IsAdministratorAsync(ct)) return null;
        var p = new { Uid = current.User.UserId, Admin = app.Value.AdminUserType };
        var all = await db.ExecuteScalarAsync($"SELECT COUNT(1) FROM NFA_RULE_MASTER M WHERE M.NRM_ACTIVE = 1 AND M.NRM_CODE = '{RuleCodes.UniversalMdm}' AND {UserDirectory.AssignedSql}", p, ct: ct);
        if (Convert.ToInt32(all ?? 0) > 0) return null;
        return (await db.QueryAsync("SELECT TRY_CONVERT(int, NUM_USER_OU) OU FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid UNION SELECT TRY_CONVERT(int, AMT_OU) FROM ACCESS_MGMT_TABLE WHERE AMT_USER_ID = @Uid AND AMT_ACTIVE = 1",
            r => r.Int("OU"), new { p.Uid }, ct: ct)).Where(x => x > 0).ToHashSet();
    }

    public async Task EnsureRoutingsInUnitsAsync(IEnumerable<long> routingIds, CancellationToken ct)
    {
        if (await UnitsAsync(ct) is not { } units) return;
        foreach (var id in routingIds.Distinct())
        {
            var ou = await db.ExecuteScalarAsync("SELECT TOP (1) TRY_CONVERT(int, NR_OU) FROM NFA_ROUTING WHERE NR_CODE = @Id", new { Id = id }, ct: ct);
            if (ou is null or DBNull || !units.Contains(Convert.ToInt32(ou))) throw new ForbiddenException($"Release strategy {id} belongs to an operating unit that you have no access to.");
        }
    }

    private static ForbiddenException Denied(UnitLimit l) => new(l.OuId < 0 ? "Your user has no operating unit yet, so nothing can be maintained. Please ask an administrator."
        : $"You maintain only the operating unit {l.Name} (Rule 12). Rule 13 is needed for other units.");

    public async Task EnsureAllUnitsAsync(CancellationToken ct)
    {
        if (await LimitAsync(ct) is { } l) throw new ForbiddenException($"This function changes or shows data of all operating units. Your rule covers only {(l.Name.Length > 0 ? l.Name : "one unit")} (Rule 12).");
    }

    public async Task EnsureUnitAsync(int ouId, CancellationToken ct)
    {
        if (await LimitAsync(ct) is { } l && l.OuId != ouId) throw Denied(l);
    }

    public Task EnsureUserAsync(long userId, CancellationToken ct) => EnsureAsync("SELECT TRY_CONVERT(int, NUM_USER_OU) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id", userId, ct);
    public Task EnsureRoutingAsync(long routingId, CancellationToken ct) => EnsureAsync("SELECT TOP (1) TRY_CONVERT(int, NR_OU) FROM NFA_ROUTING WHERE NR_CODE = @Id", routingId, ct);
    public Task EnsureDocumentAsync(string documentNo, CancellationToken ct) => EnsureAsync("SELECT TRY_CONVERT(int, NDM_OU) FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Id", documentNo, ct);
    /// <summary>Allocation of a release strategy: the user must belong to the unit.</summary>
    public Task EnsureAllocationAsync(long id, CancellationToken ct) =>
        EnsureAsync("SELECT TRY_CONVERT(int, U.NUM_USER_OU) FROM NFA_USER_RELEASE_PLANS P JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = P.NURP_USER WHERE P.NURP_ID = @Id", id, ct);
    public Task EnsureLineAsync(long line, CancellationToken ct) => EnsureAsync("SELECT TRY_CONVERT(int, NLM_OU) FROM NFA_LINE_MASTER WHERE NLM_CODE = @Id", line, ct);

    /// <summary>One approver row of a document (NFA_FOR_APPROVAL.NFA_ID); the row must belong to the document.</summary>
    public async Task EnsureApprovalRowAsync(long nfaId, string documentNo, CancellationToken ct)
    {
        await EnsureAsync("SELECT TRY_CONVERT(int, D.NDM_OU) FROM NFA_FOR_APPROVAL F JOIN NFA_DOCUMENT_MASTER D ON D.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO WHERE F.NFA_ID = @Id", nfaId, ct);
        await EnsureDocumentAsync(documentNo.Trim(), ct);
    }

    private async Task EnsureAsync(string sql, object id, CancellationToken ct)
    {
        if (await LimitAsync(ct) is not { } l) return;
        var ou = await db.ExecuteScalarAsync(sql, new { Id = id }, ct: ct);
        if (ou is null or DBNull || Convert.ToInt32(ou) != l.OuId) throw Denied(l);
    }

    /// <summary>Only the rows whose user belongs to the own unit.</summary>
    public async Task<IReadOnlyList<T>> OwnUsersAsync<T>(IReadOnlyList<T> rows, Func<T, long> userId, CancellationToken ct) =>
        await OwnAsync(rows, x => userId(x).ToString(), "SELECT CAST(NUM_USER_ID AS VARCHAR(30)) K FROM NFA_USER_MASTER WHERE TRY_CONVERT(int, NUM_USER_OU) = @Ou", ct);
    public async Task<IReadOnlyList<T>> OwnRoutingsAsync<T>(IReadOnlyList<T> rows, Func<T, long> routingId, CancellationToken ct) =>
        await OwnAsync(rows, x => routingId(x).ToString(), "SELECT DISTINCT CAST(NR_CODE AS VARCHAR(30)) K FROM NFA_ROUTING WHERE TRY_CONVERT(int, NR_OU) = @Ou", ct);
    public async Task<IReadOnlyList<T>> OwnDocumentsAsync<T>(IReadOnlyList<T> rows, Func<T, string> documentNo, CancellationToken ct) =>
        await OwnAsync(rows, documentNo, "SELECT NDM_DOCUMENT_NO K FROM NFA_DOCUMENT_MASTER WHERE TRY_CONVERT(int, NDM_OU) = @Ou", ct);

    private async Task<IReadOnlyList<T>> OwnAsync<T>(IReadOnlyList<T> rows, Func<T, string> key, string sql, CancellationToken ct)
    {
        if (await LimitAsync(ct) is not { } l) return rows;
        var own = (await db.QueryAsync(sql, r => r.Str("K"), new { Ou = l.OuId }, ct: ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.Where(x => own.Contains(key(x))).ToList();
    }
}
