using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Release Strategy Allocation administration (NFA_USER_RELEASE_PLANS). See <see cref="IReleasePlanAdminService"/>.
/// NFA_ROUTING stores business / OU / PRG / doc-type / budget as text, so every comparison to the numeric masters
/// uses TRY_CONVERT (matching ReleaseStrategyService). The allocation's NURP_CODE equals the strategy's NR_CODE.
/// </summary>
public sealed class ReleasePlanAdminService(IDbExecutor db, ILogger<ReleasePlanAdminService> logger) : IReleasePlanAdminService
{
    private static readonly IReadOnlyDictionary<int, string> BudgetNames =
        new Dictionary<int, string> { [1] = "Budgeted", [2] = "Non-Budgeted", [3] = "Not Applied" };

    private static string Budget(int b) => BudgetNames.GetValueOrDefault(b, b.ToString());

    public async Task<IReadOnlyList<ReleasePlanStrategyRow>> SearchStrategiesAsync(ReleasePlanStrategyQuery q, CancellationToken ct)
    {
        if (q.BusinessId <= 0) throw new BadRequestException("Please select the business.");
        if (q.OuId <= 0) throw new BadRequestException("Please select the operating unit.");
        Func<int?, object?> opt = v => v is > 0 ? v.Value : null;
        var sql =
            // One row per NR_CODE, also when the levels of a strategy were stored with different texts or lines.
            "SELECT S.NR_CODE, S.B, (SELECT TOP 1 NB_DESC FROM NFA_BUSINESS WHERE NB_CODE = S.B) BDESC, " +
            "S.O, (SELECT TOP 1 NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = S.O) ODESC, " +
            "S.P, " + DepartmentSql.NameOf("S.P") + " PDESC, " +
            "S.D, (SELECT TOP 1 NDT_DESC FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = S.D) DDESC, S.BD, S.LVLS " +
            "FROM (SELECT A.NR_CODE, MIN(TRY_CONVERT(bigint, A.NR_BUSINESS)) B, MIN(TRY_CONVERT(bigint, A.NR_OU)) O, MIN(TRY_CONVERT(bigint, A.NR_PRG)) P, " +
            "MIN(TRY_CONVERT(bigint, A.NR_DOC_TYPE)) D, MIN(TRY_CONVERT(int, A.NR_BUDGET_FLAG)) BD, COUNT(DISTINCT A.NR_LEVEL) LVLS FROM NFA_ROUTING A " +
            "WHERE A.NR_ACTIVE = 1 AND TRY_CONVERT(bigint, A.NR_BUSINESS) = @B AND TRY_CONVERT(bigint, A.NR_OU) = @O " +
            "AND (@P IS NULL OR TRY_CONVERT(bigint, A.NR_PRG) = @P) AND (@D IS NULL OR TRY_CONVERT(bigint, A.NR_DOC_TYPE) = @D) " +
            "AND (@Bd IS NULL OR TRY_CONVERT(int, A.NR_BUDGET_FLAG) = @Bd) " +
            "GROUP BY A.NR_CODE) S ORDER BY S.NR_CODE";
        return await db.QueryAsync(sql,
            r => new ReleasePlanStrategyRow(
                r.Long("NR_CODE"), r.Int("B"), r.StrOrNull("BDESC") ?? "", r.Int("O"), r.StrOrNull("ODESC") ?? "",
                r.Int("P"), r.StrOrNull("PDESC") ?? "", r.Int("D"), r.StrOrNull("DDESC") ?? "",
                r.Int("BD"), Budget(r.Int("BD")), r.Int("LVLS")),
            new DbParams().Add("B", q.BusinessId).Add("O", q.OuId).Add("P", opt(q.PrgId)).Add("D", opt(q.DocType)).Add("Bd", opt(q.Budget)), ct: ct);
    }

    public async Task<IReadOnlyList<ReleasePlanApproverRow>> StrategyApproversAsync(long code, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT A.NR_LEVEL, B.NUM_USER_ID, ISNULL(CONVERT(nvarchar(50), B.NUM_USER_CODE), '') UCODE, LTRIM(RTRIM(B.NUM_USER_NAME)) UNAME, " +
            "ISNULL(B.NUM_USER_MAIL, '') MAIL, A.NR_AMOUNT " +
            "FROM NFA_ROUTING A JOIN NFA_USER_MASTER B ON TRY_CONVERT(bigint, A.NR_APPROVER_ID) = B.NUM_USER_ID " +
            "WHERE A.NR_ACTIVE = 1 AND A.NR_CODE = @C ORDER BY A.NR_LEVEL",
            r => new ReleasePlanApproverRow(r.Int("NR_LEVEL"), r.Long("NUM_USER_ID"), r.Str("UCODE"), r.Str("UNAME"), r.Str("MAIL"), r.Dec("NR_AMOUNT")),
            new DbParams().Add("C", code), ct: ct);

    public async Task<IReadOnlyList<ReleasePlanUserRow>> SearchUsersAsync(string? text, CancellationToken ct, int? onlyOu = null)
    {
        var t = (text ?? string.Empty).Trim();
        var like = "%" + t + "%";
        return await db.QueryAsync(
            "SELECT TOP (50) U.NUM_USER_ID, ISNULL(CONVERT(nvarchar(50), U.NUM_USER_CODE), '') UCODE, LTRIM(RTRIM(U.NUM_USER_NAME)) UNAME, ISNULL(U.NUM_USER_MAIL, '') MAIL, " +
            "(SELECT TOP 1 NB_DESC FROM NFA_BUSINESS WHERE NB_CODE = U.NUM_USER_BUSINESS) BDESC, " +
            "(SELECT TOP 1 NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = U.NUM_USER_OU) ODESC, " +
            "" + DepartmentSql.NameOf("U.NUM_USER_PRG") + " PDESC " +
            "FROM NFA_USER_MASTER U WHERE ISNULL(U.NUM_USER_ACTIVE, 0) = 1 " +
            "AND (@T = '' OR U.NUM_USER_NAME LIKE @L OR U.NUM_USER_MAIL LIKE @L OR CONVERT(nvarchar(50), U.NUM_USER_CODE) LIKE @L) AND (@Ou IS NULL OR TRY_CONVERT(int, U.NUM_USER_OU) = @Ou) " +
            "ORDER BY U.NUM_USER_NAME",
            r => new ReleasePlanUserRow(r.Long("NUM_USER_ID"), r.Str("UCODE"), r.Str("UNAME"), r.Str("MAIL"),
                r.StrOrNull("BDESC") ?? "", r.StrOrNull("ODESC") ?? "", r.StrOrNull("PDESC") ?? ""),
            new DbParams().Add("T", t).Add("L", like).Add("Ou", onlyOu), ct: ct);
    }

    public async Task<IReadOnlyList<ReleasePlanAllocationRow>> AllocationsAsync(long userId, CancellationToken ct)
    {
        var states = (await AllocationState.LoadAsync(db, userId, ct)).Where(a => a.AllocationId > 0).ToDictionary(a => a.AllocationId);
        return await db.QueryAsync(
            "SELECT TOP (300) P.NURP_ID, P.NURP_CODE, P.NURP_DOC_TYPE, " +
            "(SELECT TOP 1 NDT_DESC FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = P.NURP_DOC_TYPE) DDESC, " +
            "P.NURP_BUDGET_FLAG, P.NURP_USER, " +
            "(SELECT TOP 1 LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = P.NURP_USER) UNAME, " +
            "(SELECT TOP 1 ISNULL(CONVERT(nvarchar(50), NUM_USER_CODE), '') FROM NFA_USER_MASTER WHERE NUM_USER_ID = P.NURP_USER) UCODE, " +
            "CONVERT(varchar(19), P.NURP_CR_DATE, 120) CRDATE, ISNULL(P.NURP_CR_USER, '') CRUSER " +
            "FROM NFA_USER_RELEASE_PLANS P WHERE ISNULL(P.NURP_ACTIVE, 1) = 1 AND (@U <= 0 OR P.NURP_USER = @U) ORDER BY P.NURP_ID DESC",
            r => new ReleasePlanAllocationRow(r.Long("NURP_ID"), r.Long("NURP_CODE"), r.Int("NURP_DOC_TYPE"),
                r.StrOrNull("DDESC") ?? "", r.Int("NURP_BUDGET_FLAG"), Budget(r.Int("NURP_BUDGET_FLAG")),
                r.Long("NURP_USER"), r.StrOrNull("UNAME") ?? "", r.StrOrNull("UCODE") ?? "", r.Str("CRDATE"), r.Str("CRUSER"), states.GetValueOrDefault(r.Long("NURP_ID"))?.Problem, states.GetValueOrDefault(r.Long("NURP_ID"))?.Note),
            new DbParams().Add("U", userId), ct: ct);
    }

    private sealed record StrategyKey(long Ou, long DocType, int Budget);

    private async Task<StrategyKey> StrategyAsync(long code, CancellationToken ct) =>
        await db.QueryFirstOrDefaultAsync(
            "SELECT TOP (1) TRY_CONVERT(bigint, NR_OU) O, TRY_CONVERT(bigint, NR_DOC_TYPE) D, TRY_CONVERT(int, NR_BUDGET_FLAG) BD FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_ACTIVE = 1 ORDER BY NR_LEVEL",
            r => new StrategyKey(r.Long("O"), r.Long("D"), r.Int("BD")), new { C = code }, ct: ct)
        ?? throw new NotFoundException("Release strategy not found or inactive.");

    private const string UserColumns =
        "U.NUM_USER_ID, ISNULL(CONVERT(nvarchar(50), U.NUM_USER_CODE), '') UCODE, LTRIM(RTRIM(U.NUM_USER_NAME)) UNAME, ISNULL(U.NUM_USER_MAIL, '') MAIL, " +
        "(SELECT TOP 1 NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = TRY_CONVERT(bigint, U.NUM_USER_OU)) ODESC, ";

    /// <summary>User U has the strategy @C: allocation screen or User Maintenance (the same rule as <see cref="AllocationState.Rank"/>).</summary>
    private const string HasPlan = "EXISTS (SELECT 1 FROM NFA_USER_RELEASE_PLANS X WHERE ISNULL(X.NURP_ACTIVE, 1) = 1 AND TRY_CONVERT(bigint, X.NURP_CODE) = @C AND TRY_CONVERT(bigint, X.NURP_USER) = U.NUM_USER_ID)";

    public async Task<IReadOnlyList<ReleasePlanMemberRow>> MembersAsync(long code, CancellationToken ct)
    {
        await StrategyAsync(code, ct);
        var states = (await AllocationState.LoadAsync(db, 0, ct)).Where(a => a.Code == code).GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.First());
        return await db.QueryAsync(
            "SELECT " + UserColumns + DepartmentSql.NameOf("TRY_CONVERT(bigint, U.NUM_USER_PRG)") + " PDESC, ISNULL(U.NUM_USER_ACTIVE, 0) ACT, " +
            "CASE WHEN P.NURP_ID IS NULL THEN 0 ELSE 1 END BY_PLAN, CASE WHEN U.NUM_RELEASE_STRATEGY_ID = @C THEN 1 ELSE 0 END BY_USER, " +
            "ISNULL(CONVERT(varchar(19), P.NURP_CR_DATE, 120), '') CRDATE, ISNULL(P.NURP_CR_USER, '') CRUSER " +
            "FROM NFA_USER_MASTER U OUTER APPLY (SELECT TOP (1) L.NURP_ID, L.NURP_CR_DATE, L.NURP_CR_USER FROM NFA_USER_RELEASE_PLANS L " +
            "WHERE ISNULL(L.NURP_ACTIVE, 1) = 1 AND TRY_CONVERT(bigint, L.NURP_CODE) = @C AND TRY_CONVERT(bigint, L.NURP_USER) = U.NUM_USER_ID ORDER BY L.NURP_ID DESC) P " +
            "WHERE P.NURP_ID IS NOT NULL OR U.NUM_RELEASE_STRATEGY_ID = @C ORDER BY UNAME",
            r => new ReleasePlanMemberRow(r.Long("NUM_USER_ID"), r.Str("UCODE"), r.Str("UNAME"), r.Str("MAIL"), r.StrOrNull("ODESC") ?? "", r.StrOrNull("PDESC") ?? "",
                r.Int("ACT") == 1, r.Int("BY_PLAN") == 1, r.Int("BY_USER") == 1, r.Str("CRDATE"), r.Str("CRUSER"),
                states.GetValueOrDefault(r.Long("NUM_USER_ID"))?.Problem, states.GetValueOrDefault(r.Long("NUM_USER_ID"))?.Note),
            new { C = code }, ct: ct);
    }

    public async Task<IReadOnlyList<ReleasePlanCandidateRow>> CandidatesAsync(long code, CancellationToken ct)
    {
        var s = await StrategyAsync(code, ct);
        return await db.QueryAsync(
            "SELECT " + UserColumns + DepartmentSql.NameOf("TRY_CONVERT(bigint, U.NUM_USER_PRG)") + " PDESC, CASE WHEN TRY_CONVERT(bigint, U.NUM_USER_OU) = @O THEN 1 ELSE 0 END OWN, " +
            "(SELECT MAX(TRY_CONVERT(bigint, N.NURP_CODE)) FROM NFA_USER_RELEASE_PLANS N WHERE ISNULL(N.NURP_ACTIVE, 1) = 1 AND TRY_CONVERT(bigint, N.NURP_USER) = U.NUM_USER_ID " +
            "AND TRY_CONVERT(bigint, N.NURP_DOC_TYPE) = @D AND TRY_CONVERT(int, N.NURP_BUDGET_FLAG) = @Bd) PRESENT " +
            "FROM NFA_USER_MASTER U WHERE ISNULL(U.NUM_USER_ACTIVE, 0) = 1 AND ISNULL(U.NUM_RELEASE_STRATEGY_ID, 0) <> @C AND NOT " + HasPlan + " " +
            "AND (TRY_CONVERT(bigint, U.NUM_USER_OU) = @O OR EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE T WHERE T.AMT_USER_ID = U.NUM_USER_ID AND T.AMT_OU = @O AND T.AMT_ACTIVE = 1)) ORDER BY UNAME",
            r => new ReleasePlanCandidateRow(r.Long("NUM_USER_ID"), r.Str("UCODE"), r.Str("UNAME"), r.Str("MAIL"), r.StrOrNull("ODESC") ?? "", r.StrOrNull("PDESC") ?? "",
                r.Int("OWN") == 1, r["PRESENT"] is DBNull or null ? null : r.Long("PRESENT")),
            new { C = code, O = s.Ou, D = s.DocType, Bd = s.Budget }, ct: ct);
    }

    public async Task<string> RemoveMemberAsync(CurrentUser by, long code, long userId, CancellationToken ct)
    {
        if (code <= 0 || userId <= 0) throw new BadRequestException("Please select a release strategy and a user.");
        var changed = await db.InTransactionAsync(async s =>
            await s.ExecuteAsync(
                "UPDATE NFA_USER_RELEASE_PLANS SET NURP_ACTIVE = 2, NURP_MD_DATE = GETDATE(), NURP_MD_USER = @By " +
                "WHERE ISNULL(NURP_ACTIVE, 1) = 1 AND TRY_CONVERT(bigint, NURP_CODE) = @C AND TRY_CONVERT(bigint, NURP_USER) = @U",
                new { By = by.UserName, C = code, U = userId }, ct: ct) +
            await s.ExecuteAsync(
                "UPDATE NFA_USER_MASTER SET NUM_RELEASE_STRATEGY_ID = NULL, CH_USER = @By, CH_DATE = GETDATE() WHERE NUM_USER_ID = @U AND NUM_RELEASE_STRATEGY_ID = @C",
                new { By = by.UserName, C = code, U = userId }, ct: ct), ct: ct);
        if (changed == 0) throw new NotFoundException("The user does not have this release strategy any more.");
        logger.LogInformation("Release strategy {Code} removed from user {User} by {By}", code, userId, by.UserId);
        return $"Release strategy {code} removed from the user.";
    }

    public async Task<string> AllocateAsync(CurrentUser by, long code, long userId, CancellationToken ct)
    {
        if (code <= 0) throw new BadRequestException("Please select a release strategy.");
        if (userId <= 0) throw new BadRequestException("Please select a user.");

        // Document type & budget come from the strategy, so the stored NURP_CODE always resolves back to a real NR_CODE.
        var meta = await db.QueryAsync(
            "SELECT TOP (1) TRY_CONVERT(bigint, NR_DOC_TYPE) D, TRY_CONVERT(int, NR_BUDGET_FLAG) Bd FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_ACTIVE = 1",
            r => (D: r.Long("D"), Bd: r.Int("Bd")), new DbParams().Add("C", code), ct: ct);
        if (meta.Count == 0) throw new NotFoundException("Release strategy not found or inactive.");
        var (docType, budget) = (meta[0].D, meta[0].Bd);

        var userName = Convert.ToString(await db.ExecuteScalarAsync(
            "SELECT TOP (1) LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = @U AND ISNULL(NUM_USER_ACTIVE, 0) = 1",
            new DbParams().Add("U", userId), ct: ct));
        if (string.IsNullOrEmpty(userName)) throw new NotFoundException("User not found or inactive.");

        var replaced = await db.InTransactionAsync(async s =>
        {
            // Supersede any other active allocation for this (doc type, budget, user) so only one active row remains.
            var old = await s.ExecuteAsync(
                "UPDATE NFA_USER_RELEASE_PLANS SET NURP_ACTIVE = 2, NURP_MD_DATE = GETDATE(), NURP_MD_USER = @By " +
                "WHERE ISNULL(NURP_ACTIVE, 1) = 1 AND NURP_DOC_TYPE = @D AND NURP_BUDGET_FLAG = @Bd AND NURP_USER = @U",
                new { By = by.UserName, D = docType, Bd = budget, U = userId }, ct: ct);
            await s.ExecuteAsync(
                "INSERT INTO NFA_USER_RELEASE_PLANS (NURP_CODE, NURP_DOC_TYPE, NURP_BUDGET_FLAG, NURP_USER, NURP_ACTIVE, NURP_CR_DATE, NURP_CR_USER) " +
                "VALUES (@C, @D, @Bd, @U, 1, GETDATE(), @By)",
                new { C = code, D = docType, Bd = budget, U = userId, By = by.UserName }, ct: ct);
            return old > 0;
        }, ct: ct);

        logger.LogInformation("Release strategy {Code} allocated to user {User} ({DocType}/{Budget}) by {By}", code, userId, docType, budget, by.UserId);
        var state = (await AllocationState.LoadAsync(db, userId, ct)).FirstOrDefault(a => a.AllocationId > 0 && a.Code == code);
        return $"Release strategy {code} allocated to {userName.Trim()}{(replaced ? $" (previous allocation for {Budget(budget)} / this document type was replaced)" : "")}." +
            (state?.Problem is { } problem ? $" It is not used yet: {problem}." : state?.Note is { } note ? $" Please note: {note}." : "");
    }

    public async Task<string> DeallocateAsync(CurrentUser by, long id, CancellationToken ct)
    {
        var n = await db.ExecuteAsync(
            "UPDATE NFA_USER_RELEASE_PLANS SET NURP_ACTIVE = 2, NURP_MD_DATE = GETDATE(), NURP_MD_USER = @By WHERE NURP_ID = @Id AND ISNULL(NURP_ACTIVE, 1) = 1",
            new { By = by.UserName, Id = id }, ct: ct);
        if (n == 0) throw new NotFoundException("Allocation not found or already removed.");
        logger.LogInformation("Release-strategy allocation {Id} removed by {By}", id, by.UserId);
        return "Allocation removed.";
    }
}
