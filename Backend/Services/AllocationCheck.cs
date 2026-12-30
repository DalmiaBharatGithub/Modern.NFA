using NFA.Api.Data;
using NFA.Api.Interfaces;

namespace NFA.Api.Services;

/// <summary>
/// Why a release strategy allocated to a user is not used by an NFA. An NFA uses an allocated strategy (Release Strategy Allocation, or
/// the Release Strategy ID of the user) only when it is active and belongs to the business and operating unit of the user. The department may be another one.
/// </summary>
/// <param name="AllocationId">NFA_USER_RELEASE_PLANS.NURP_ID; 0 = the Release Strategy ID in User Maintenance.</param>
/// <param name="Problem">null = the strategy is used.</param>
/// <param name="Note">The strategy is used although it is for another department.</param>
public sealed record AllocationState(long AllocationId, long Code, long UserId, int DocType, int Budget, string? Problem, string? Note = null)
{
    /// <summary>True when strategy R (NFA_ROUTING) is allocated to user U; 1 = allocation screen, 2 = User Maintenance, 3 = not allocated.</summary>
    internal const string Rank =
        "CASE WHEN EXISTS (SELECT 1 FROM NFA_USER_RELEASE_PLANS P WHERE ISNULL(P.NURP_ACTIVE, 1) = 1 AND TRY_CONVERT(bigint, P.NURP_CODE) = R.NR_CODE AND TRY_CONVERT(bigint, P.NURP_USER) = U.NUM_USER_ID) THEN 1 " +
        "WHEN U.NUM_RELEASE_STRATEGY_ID = R.NR_CODE THEN 2 ELSE 3 END";

    /// <param name="userId">0 = all users.</param>
    public static async Task<IReadOnlyList<AllocationState>> LoadAsync(IDbSession db, long userId, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT P.ALC_ID, P.CODE, P.USR, R.B, R.O, R.P, R.D, R.BD, ISNULL(TRY_CONVERT(bigint, U.NUM_USER_BUSINESS), 0) UB, ISNULL(TRY_CONVERT(bigint, U.NUM_USER_OU), 0) UO, ISNULL(TRY_CONVERT(bigint, U.NUM_USER_PRG), 0) UP, " +
            "(SELECT MIN(NB_DESC) FROM NFA_BUSINESS WHERE NB_CODE = R.B) BN, (SELECT MIN(NB_DESC) FROM NFA_BUSINESS WHERE NB_CODE = TRY_CONVERT(bigint, U.NUM_USER_BUSINESS)) UBN, " +
            "(SELECT MIN(NOU_OU_DESC) FROM NFA_OPERATING_UNITS WHERE NOU_CODE = R.O) ONM, (SELECT MIN(NOU_OU_DESC) FROM NFA_OPERATING_UNITS WHERE NOU_CODE = TRY_CONVERT(bigint, U.NUM_USER_OU)) UON, " +
            "(SELECT MIN(DEP_NAME) FROM NFA_V_DEPARTMENT WHERE DEP_CODE = R.P) PN, (SELECT MIN(DEP_NAME) FROM NFA_V_DEPARTMENT WHERE DEP_CODE = TRY_CONVERT(bigint, U.NUM_USER_PRG)) UPN " +
            "FROM (SELECT NURP_ID ALC_ID, TRY_CONVERT(bigint, NURP_CODE) CODE, TRY_CONVERT(bigint, NURP_USER) USR FROM NFA_USER_RELEASE_PLANS WHERE ISNULL(NURP_ACTIVE, 1) = 1 " +
            "UNION ALL SELECT 0, NUM_RELEASE_STRATEGY_ID, NUM_USER_ID FROM NFA_USER_MASTER WHERE NUM_RELEASE_STRATEGY_ID > 0) P " +
            "JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = P.USR " +
            "LEFT JOIN (SELECT NR_CODE, MIN(TRY_CONVERT(bigint, NR_BUSINESS)) B, MIN(TRY_CONVERT(bigint, NR_OU)) O, MIN(TRY_CONVERT(bigint, NR_PRG)) P, MIN(TRY_CONVERT(bigint, NR_DOC_TYPE)) D, MIN(TRY_CONVERT(int, NR_BUDGET_FLAG)) BD " +
            "FROM NFA_ROUTING WHERE NR_ACTIVE = 1 GROUP BY NR_CODE) R ON R.NR_CODE = P.CODE " +
            "WHERE (@U <= 0 OR P.USR = @U) ORDER BY P.ALC_ID DESC",
            r =>
            {
                string? problem = null, note = null;
                if (r["B"] is DBNull or null) problem = "the strategy is not active";
                else if (r.Int("BD") is not (1 or 2)) problem = "its plan is neither Budgeted nor Non-Budgeted, and an NFA always has one of these";
                else
                {
                    var differs = new List<string>();
                    void Compare(string what, string code, string userCode, string name, string userName)
                    {
                        if (r.Long(code) != r.Long(userCode)) differs.Add($"{what} is {Name(name, code)}, but the user has {Name(userName, userCode)}");
                    }
                    string Name(string column, string code) => r.StrOrNull(column) is { Length: > 0 } n ? $"'{n.Trim()}'" : r.Long(code) > 0 ? $"code {r.Long(code)}" : "none";
                    Compare("business", "B", "UB", "BN", "UBN");
                    Compare("operating unit", "O", "UO", "ONM", "UON");
                    if (differs.Count > 0) problem = "its " + string.Join("; its ", differs);
                    else if (r.Long("P") != r.Long("UP")) note = $"strategy of department {Name("PN", "P")}; the user has {Name("UPN", "UP")}";
                }
                return new AllocationState(r.Long("ALC_ID"), r.Long("CODE"), r.Long("USR"), r.Int("D"), r.Int("BD"), problem, note);
            }, new { U = userId }, ct: ct);
}
