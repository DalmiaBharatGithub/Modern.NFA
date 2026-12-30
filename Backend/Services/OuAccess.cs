using NFA.Api.Interfaces;
using NFA.Api.Data;
using NFA.Api.DTOs;

namespace NFA.Api.Services;

/// <summary>The screens whose documents are limited per Operating Unit (Rules 5, 7, 9).</summary>
public enum AccessArea { Dashboard, FindNfa, Report, ActivityLog }

/// <summary>
/// Rules 5, 6, 7 and 9 as one SQL predicate over NFA_DOCUMENT_MASTER (alias A).
/// ADMIN users and universal approvers: no restriction. Everyone else: only Operating Units with an active entry in
/// ACCESS_MGMT_TABLE that allows the screen – the user's own documents (created, approving, reviewing), or every document of the
/// unit when the entry has scope 2 (or the user is the unit universal approver of that unit).
/// An inactive rule takes its part out: 5 = the limit to own documents, 6 = the exception for universal approvers (ADMIN and Super Users always see everything),
/// 7 = the limit to assigned units, 9 = every limit of the Activity Log. The same happens on Find NFA or the NFA Register when that page
/// is taken out of rule 5, 6 or 7 on the Rules screen; the dashboard always follows these rules.
/// </summary>
public static class OuAccess
{
    public const int OwnDocuments = 1, AllDocuments = 2;

    /// <summary>Inactive built-in rules, and "RULE_05:Report" for a page that is not part of an active rule 5, 6 or 7.</summary>
    public static async Task<IReadOnlySet<string>> RulesOffAsync(IDbSession db, CancellationToken ct) =>
        (await db.QueryAsync(
            "SELECT M.NRM_CODE FROM NFA_RULE_MASTER M WHERE M.NRM_TYPE = 'SYSTEM' AND M.NRM_ACTIVE <> 1 " +
            "UNION ALL SELECT CONCAT(M.NRM_CODE, ':', P.AREA) FROM NFA_RULE_MASTER M CROSS JOIN (SELECT 'logs' FORM, 'FindNfa' AREA UNION ALL SELECT 'reports', 'Report') P " +
            $"WHERE M.NRM_CODE IN ('{RuleCodes.OwnDocuments}', '{RuleCodes.AllUnits}', '{RuleCodes.UnitAccess}') AND M.NRM_ACTIVE = 1 " +
            "AND EXISTS (SELECT 1 FROM NFA_RULE_ITEM I WHERE I.NRI_RULE_ID = M.NRM_ID) " +
            "AND NOT EXISTS (SELECT 1 FROM NFA_RULE_ITEM I WHERE I.NRI_RULE_ID = M.NRM_ID AND (I.NRI_TARGET = P.FORM OR I.NRI_COMPONENT = 'MENU'))",
            r => r.Str("NRM_CODE"), ct: ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool Off(LogUserContextDto ctx, string code, AccessArea area) => ctx.RulesOff.Contains(code) || ctx.RulesOff.Contains($"{code}:{area}");

    /// <summary>ADMIN and Super Users always; universal approvers by Rule 6.</summary>
    public static bool SeesAllUnits(LogUserContextDto ctx, int adminUserType, AccessArea area) =>
        ctx.UserType == adminUserType || (!Off(ctx, RuleCodes.AllUnits, area) && ctx.UniversalApprover == 1);

    /// <summary>The unit list of a screen is not limited: rule 6, or the rule that limits it is inactive.</summary>
    public static bool AllUnits(LogUserContextDto ctx, int adminUserType, AccessArea area) =>
        SeesAllUnits(ctx, adminUserType, area) || Off(ctx, RuleCodes.UnitAccess, area) || (area == AccessArea.ActivityLog && ctx.RulesOff.Contains(RuleCodes.ActivityLog));

    /// <summary>null = no restriction. Adds @AccUid, @AccOu and @AccUnit to <paramref name="p"/>.</summary>
    public static string? Clause(long userId, LogUserContextDto ctx, int adminUserType, AccessArea area, DbParams p)
    {
        if (SeesAllUnits(ctx, adminUserType, area) || (area == AccessArea.ActivityLog && ctx.RulesOff.Contains(RuleCodes.ActivityLog))) return null;
        bool own = !Off(ctx, RuleCodes.OwnDocuments, area), units = !Off(ctx, RuleCodes.UnitAccess, area);
        if (!own && !units) return null;
        p.Add("AccUid", userId).Add("AccOu", ctx.OuId).Add("AccUnit", ctx.UnitApprover);
        const string mine = "A.NDM_USER_ID = @AccUid " +
            "OR EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL ACF WHERE ACF.NFA_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND ACF.NFA_APPROVER_ID = @AccUid) " +
            "OR EXISTS (SELECT 1 FROM NFA_PEER_REVIEW ACP WHERE ACP.NPR_DOCUMENT_NO = A.NDM_DOCUMENT_NO AND ACP.NPR_REVIEWER_ID = @AccUid)";
        if (!units) return $"((@AccUnit = 1 AND A.NDM_OU = @AccOu) OR {mine})";
        return $"EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE ACC WHERE ACC.AMT_USER_ID = @AccUid AND ACC.AMT_OU = A.NDM_OU AND ACC.AMT_ACTIVE = 1 AND ACC.{Column(area)} = 1" +
               (own ? $" AND (ACC.AMT_SCOPE = 2 OR (@AccUnit = 1 AND ACC.AMT_OU = @AccOu) OR {mine})" : string.Empty) + ")";
    }

    public static string Column(AccessArea area) => area switch
    {
        AccessArea.Dashboard => "AMT_DASHBOARD",
        AccessArea.FindNfa => "AMT_FIND_NFA",
        AccessArea.Report => "AMT_REPORT",
        AccessArea.ActivityLog => "AMT_ACTIVITY_LOG",
        _ => throw new ArgumentOutOfRangeException(nameof(area)),
    };

    public static AccessArea Parse(string? area) => (area ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "DASHBOARD" => AccessArea.Dashboard,
        "REPORT" => AccessArea.Report,
        "ACTIVITY" => AccessArea.ActivityLog,
        _ => AccessArea.FindNfa,
    };
}
