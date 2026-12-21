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
            "SELECT A.NR_CODE, " +
            "TRY_CONVERT(bigint, A.NR_BUSINESS) B, (SELECT TOP 1 NB_DESC FROM NFA_BUSINESS WHERE NB_CODE = TRY_CONVERT(bigint, A.NR_BUSINESS)) BDESC, " +
            "TRY_CONVERT(bigint, A.NR_OU) O, (SELECT TOP 1 NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = TRY_CONVERT(bigint, A.NR_OU)) ODESC, " +
            "TRY_CONVERT(bigint, A.NR_PRG) P, (SELECT TOP 1 ISNULL(NPG_DESC2, NPG_DESC) FROM NFA_PR_GROUP WHERE NPG_CODE = TRY_CONVERT(bigint, A.NR_PRG)) PDESC, " +
            "TRY_CONVERT(bigint, A.NR_DOC_TYPE) D, (SELECT TOP 1 NDT_DESC FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = TRY_CONVERT(bigint, A.NR_DOC_TYPE)) DDESC, " +
            "TRY_CONVERT(int, A.NR_BUDGET_FLAG) BD, COUNT(DISTINCT A.NR_LEVEL) LVLS " +
            "FROM NFA_ROUTING A " +
            "WHERE A.NR_ACTIVE = 1 AND TRY_CONVERT(bigint, A.NR_BUSINESS) = @B AND TRY_CONVERT(bigint, A.NR_OU) = @O " +
            "AND (@P IS NULL OR TRY_CONVERT(bigint, A.NR_PRG) = @P) AND (@D IS NULL OR TRY_CONVERT(bigint, A.NR_DOC_TYPE) = @D) " +
            "AND (@Bd IS NULL OR TRY_CONVERT(int, A.NR_BUDGET_FLAG) = @Bd) " +
            "GROUP BY A.NR_CODE, A.NR_BUSINESS, A.NR_OU, A.NR_PRG, A.NR_DOC_TYPE, A.NR_BUDGET_FLAG ORDER BY A.NR_CODE";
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

    public async Task<IReadOnlyList<ReleasePlanUserRow>> SearchUsersAsync(string? text, CancellationToken ct)
    {
        var t = (text ?? string.Empty).Trim();
        var like = "%" + t + "%";
        return await db.QueryAsync(
            "SELECT TOP (50) U.NUM_USER_ID, ISNULL(CONVERT(nvarchar(50), U.NUM_USER_CODE), '') UCODE, LTRIM(RTRIM(U.NUM_USER_NAME)) UNAME, ISNULL(U.NUM_USER_MAIL, '') MAIL, " +
            "(SELECT TOP 1 NB_DESC FROM NFA_BUSINESS WHERE NB_CODE = U.NUM_USER_BUSINESS) BDESC, " +
            "(SELECT TOP 1 NOU_OU_DESC FROM NFA_OPERATING_UNITS WHERE NOU_CODE = U.NUM_USER_OU) ODESC, " +
            "(SELECT TOP 1 ISNULL(NPG_DESC2, NPG_DESC) FROM NFA_PR_GROUP WHERE NPG_CODE = U.NUM_USER_PRG) PDESC " +
            "FROM NFA_USER_MASTER U WHERE ISNULL(U.NUM_USER_ACTIVE, 0) = 1 " +
            "AND (@T = '' OR U.NUM_USER_NAME LIKE @L OR U.NUM_USER_MAIL LIKE @L OR CONVERT(nvarchar(50), U.NUM_USER_CODE) LIKE @L) " +
            "ORDER BY U.NUM_USER_NAME",
            r => new ReleasePlanUserRow(r.Long("NUM_USER_ID"), r.Str("UCODE"), r.Str("UNAME"), r.Str("MAIL"),
                r.StrOrNull("BDESC") ?? "", r.StrOrNull("ODESC") ?? "", r.StrOrNull("PDESC") ?? ""),
            new DbParams().Add("T", t).Add("L", like), ct: ct);
    }

    public async Task<IReadOnlyList<ReleasePlanAllocationRow>> AllocationsAsync(long userId, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT TOP (300) P.NURP_ID, P.NURP_CODE, P.NURP_DOC_TYPE, " +
            "(SELECT TOP 1 NDT_DESC FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = P.NURP_DOC_TYPE) DDESC, " +
            "P.NURP_BUDGET_FLAG, P.NURP_USER, " +
            "(SELECT TOP 1 LTRIM(RTRIM(NUM_USER_NAME)) FROM NFA_USER_MASTER WHERE NUM_USER_ID = P.NURP_USER) UNAME, " +
            "(SELECT TOP 1 ISNULL(CONVERT(nvarchar(50), NUM_USER_CODE), '') FROM NFA_USER_MASTER WHERE NUM_USER_ID = P.NURP_USER) UCODE, " +
            "CONVERT(varchar(19), P.NURP_CR_DATE, 120) CRDATE, ISNULL(P.NURP_CR_USER, '') CRUSER " +
            "FROM NFA_USER_RELEASE_PLANS P WHERE ISNULL(P.NURP_ACTIVE, 1) = 1 AND (@U <= 0 OR P.NURP_USER = @U) ORDER BY P.NURP_ID DESC",
            r => new ReleasePlanAllocationRow(r.Long("NURP_ID"), r.Long("NURP_CODE"), r.Int("NURP_DOC_TYPE"),
                r.StrOrNull("DDESC") ?? "", r.Int("NURP_BUDGET_FLAG"), Budget(r.Int("NURP_BUDGET_FLAG")),
                r.Long("NURP_USER"), r.StrOrNull("UNAME") ?? "", r.StrOrNull("UCODE") ?? "", r.Str("CRDATE"), r.Str("CRUSER")),
            new DbParams().Add("U", userId), ct: ct);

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
        return replaced
            ? $"Release strategy {code} allocated to {userName.Trim()} (previous allocation for {Budget(budget)} / this document type was replaced)."
            : $"Release strategy {code} allocated to {userName.Trim()}.";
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
