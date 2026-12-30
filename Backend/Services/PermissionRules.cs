using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Codes of the built-in rules in NFA_RULE_MASTER. Each can be switched off on the Rules screen; 5-11 only by an ADMIN.</summary>
public static class RuleCodes
{
    public const string DefaultPermissions = "RULE_01";
    public const string NfaApproval = "RULE_02";
    public const string SmeInitiator = "RULE_03";
    public const string SmeReview = "RULE_04";
    /// <summary>Only the user's own documents of a unit. Off: every document of the units the user may see.</summary>
    public const string OwnDocuments = "RULE_05";
    /// <summary>Universal approvers see all units. Off: they follow rules 5 and 7 like everybody. ADMIN and Super Users always see all units.</summary>
    public const string AllUnits = "RULE_06";
    /// <summary>Units per user in ACCESS_MGMT_TABLE. Off: no limit to units.</summary>
    public const string UnitAccess = "RULE_07";
    /// <summary>Custom NFA has its own permission. Off: whoever can open CAPEX can open Custom NFA.</summary>
    public const string CustomNfa = "RULE_08";
    /// <summary>The Activity Log follows rules 5, 6 and 7. Off: it shows all units to everyone who can open it.</summary>
    public const string ActivityLog = "RULE_09";
    /// <summary>Master Maintenance for ADMIN only. Off: normal permissions (group, individual).</summary>
    public const string MasterMaintenance = "RULE_10";
    /// <summary>Administration for ADMIN and MDM with access. Off: normal permissions (group, individual).</summary>
    public const string Administration = "RULE_11";
    /// <summary>MDM user of one operating unit (the own one): Master Maintenance, Administration and the HR4U discrepancy report, limited to that unit (<see cref="UnitScope"/>).</summary>
    public const string UnitMdm = "RULE_12";
    /// <summary>MDM user of all operating units: Master Maintenance, Administration and the HR4U discrepancy report.</summary>
    public const string UniversalMdm = "RULE_13";
    public static bool IsMdm(string code) => code is UnitMdm or UniversalMdm;
    /// <summary>Screens whose settings apply to all units, so Rule 12 cannot open them.</summary>
    public static readonly string[] NotForOneUnit = [Forms.Rules, Forms.Scheduler];
    /// <summary>NFA_RULE_ITEM component and target of the SME button (= <see cref="ApprovalButtons.Sme"/>).</summary>
    public const string SmeButton = "SME_BUTTON";

    /// <summary>What a built-in rule applies to when NFA_RULE_ITEM has no rows for it.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> DefaultItems = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
    {
        [NfaApproval] = Set(Forms.Approval), [SmeInitiator] = Set(ApprovalButtons.Sme), [SmeReview] = Set(Forms.SmeReview),
        [OwnDocuments] = Set(Forms.Logs, Forms.Reports), [AllUnits] = Set(Forms.Logs, Forms.Reports), [UnitAccess] = Set(Forms.Logs, Forms.Reports),
        [CustomNfa] = Set(Forms.CustomDocument), [ActivityLog] = Set(Forms.ActivityLog),
        [MasterMaintenance] = Set(Forms.Masters), [Administration] = Set(Forms.Users, Forms.Routing, Forms.Separation, Forms.Rules),
        [UnitMdm] = Set(Forms.Masters, Forms.Users, Forms.SyncUser, Forms.MissingEmployees, Forms.DiscrepancyReport, Forms.SyncErrors, Forms.Authorisation, Forms.Routing, Forms.ReleaseAllocation, Forms.Separation),
        [UniversalMdm] = Set(Forms.Masters, Forms.Users, Forms.SyncUser, Forms.MissingEmployees, Forms.DiscrepancyReport, Forms.SyncErrors, Forms.Authorisation, Forms.Routing, Forms.ReleaseAllocation, Forms.Separation, Forms.Rules, Forms.Scheduler),
    };
    private static HashSet<string> Set(params string[] forms) => new(forms, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Entries a built-in rule can contain; null = every menu, submenu and button. Rules 5-9 limit documents (or one page), so other entries would have no effect.
    /// </summary>
    public static IReadOnlyList<string>? Selectable(string code) => code switch
    {
        OwnDocuments or AllUnits or UnitAccess => [Forms.Logs, Forms.Reports],
        CustomNfa => [Forms.CustomDocument],
        ActivityLog => [Forms.ActivityLog],
        UnitMdm => MenuCatalog.Entries.Select(e => e.Form).Where(f => !NotForOneUnit.Contains(f)).ToList(),
        _ => null,
    };
}

/// <summary>Everything the permission decision needs for one user (loaded in one query by <see cref="UserDirectory"/>).</summary>
public sealed class AccessFacts
{
    public bool UserActive { get; init; }
    /// <summary>User type ADMIN, or Super User = Yes.</summary>
    public bool IsAdminType { get; init; }
    /// <summary>MDM user of one operating unit: Rule 12 without Rule 13.</summary>
    public bool OneUnitOnly { get; init; }
    /// <summary>Member of the active MDM group.</summary>
    public bool IsMdm { get; init; }
    /// <summary>ACCESS_MGMT_TABLE.AMT_ADMIN_ACCESS = 1 on an active entry (Rule 11; only counts for MDM users).</summary>
    public bool AdministrationGranted { get; init; }
    /// <summary>Rule 2 is given to the user type or the user, or the user is approver on a document or in an active release strategy.</summary>
    public bool IsApprover { get; init; }
    /// <summary>NUM_SME_FLAG is Yes, or Rule 4 is given to the user type or the user.</summary>
    public bool SmeFlag { get; init; }
    /// <summary>NUM_SME_INITIATOR is Yes, or Rule 3 is given to the user type or the user.</summary>
    public bool SmeInitiator { get; init; }
    /// <summary>A collaboration / SME review is or was addressed to the user, so the user must be able to open it.</summary>
    public bool HasPeerReviews { get; init; }
    public bool HasSmeReviews { get; init; }
    /// <summary>Forms (and "SME_BUTTON") given by Rule 1 and custom rules → names of the rules.</summary>
    public IReadOnlyDictionary<string, string> RuleGrants { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Forms restricted to a group → true when the user is in an active group allowed for that form.</summary>
    public IReadOnlyDictionary<string, bool> Restrictions { get; init; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Forms granted to the user by at least one active group.</summary>
    public IReadOnlySet<string> GroupGrants { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Built-in rules that are inactive (<see cref="RuleCodes"/>).</summary>
    public IReadOnlySet<string> RulesOff { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>What the built-in rules apply to (NFA_RULE_ITEM); a rule without rows uses <see cref="RuleCodes.DefaultItems"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> RuleItems { get; init; } = RuleCodes.DefaultItems;
    /// <summary>Individual rows (NFA_USER_AUTHORISATION) per (form, access type): 2 = denied (wins), 1 = granted.</summary>
    public IReadOnlyDictionary<(string Form, string Type), int> Individual { get; init; } = new Dictionary<(string, string), int>();
}

/// <summary>
/// Permission precedence – no simple OR:
///   1. inactive user → denied; ADMIN user type or Super User → everything, a denial has no effect
///   2. entries of Rule 10 (Master Maintenance) → ADMIN users only; entries of Rule 11 (Administration) → MDM users with Administration
///      access in ACCESS_MGMT_TABLE. Rule 12 / 13 (MDM users), a custom rule (only an ADMIN can put these entries into one) or rules 2-4 can give them to others
///   3. automatic access: the entries of Rule 2 for approvers, Rule 3 for SME initiators, Rule 4 for SMEs, and reviews addressed to the user.
///      It follows the user's role, so an individual "No" (many are unticked boxes of the old screen) does not remove it
///   4. any other form restricted to a group and user not in that group → denied
///   5. individual row NUA_ACCESS = 2 → denied; = 1 → granted
///   6. a rule given to the user type or the user, or any active group of the user, grants the form → granted
///   7. otherwise denied
/// A submenu with a parent (Scheduler → User Maintenance, one master table → Master Maintenance) uses the parent's settings while it has none.
/// Buttons of NFA Approval: see <see cref="DecideButton"/>.
/// Create / modify / delete / view: only when access is granted; an individual row of that type with 2 removes the right,
/// otherwise the right follows access.
/// </summary>
public static class PermissionRules
{
    public const string AccessType = "NUA_ACCESS";
    public const int Yes = 1, No = 2;

    /// <summary>"Flag &gt; 0" of the authorisation rules. Flags are stored 1 = Yes and 2 = No (0 / NULL in old rows = No), so 2 must not count.</summary>
    public static bool FlagOn(int value) => value > 0 && value != No;

    /// <summary>The same test as a SQL expression for one flag column.</summary>
    public static string FlagOnSql(string column) => $"(ISNULL({column},0) > 0 AND {column} <> 2)";

    public static bool CanAccess(AccessFacts f, string form) => Decide(f, form).Access;

    /// <summary>True when the individual setting on the authorisation screen cannot change the result.</summary>
    public static bool IsFixed(AccessFacts f, string form) => Decide(f, form).Fixed;

    /// <summary>Why the user does or does not have the form – shown on the authorisation screen.</summary>
    public static string Explain(AccessFacts f, string form) => Decide(f, form).Reason;

    public static int Right(AccessFacts f, string form, string type)
    {
        if (!CanAccess(f, form)) return 0;
        if (f.IsAdminType) return 1;
        return f.Individual.TryGetValue((form, type), out var v) && v == No ? 0 : 1;
    }

    /// <summary>Rule 3: the SME button on the NFA Approval cards.</summary>
    public static bool SmeButton(AccessFacts f) => CanAccess(f, ApprovalButtons.Sme);

    private readonly record struct Decision(bool Access, bool Fixed, string Reason);

    private static Decision Decide(AccessFacts f, string form)
    {
        if (!f.UserActive) return new Decision(false, true, "User inactive");
        if (f.IsAdminType) return new Decision(true, true, "Administrator");   // user type Admin or Super User: everything
        if (f.OneUnitOnly && RuleCodes.NotForOneUnit.Contains(form, StringComparer.OrdinalIgnoreCase)) return new Decision(false, true, "For all operating units: Admin or Rule 13");
        if (ApprovalButtons.Is(form)) return DecideButton(f, form);
        if (f.RulesOff.Contains(RuleCodes.CustomNfa) && form.Equals(Forms.CustomDocument, StringComparison.OrdinalIgnoreCase))
            return Decide(f, Forms.MfgCapex) with { Fixed = true, Reason = "Same as CAPEX NFA (Rule 8 is inactive)" };

        var parent = MenuCatalog.ParentOf(form);
        var own = Own(f, form);
        if (own == 0 && parent is not null) own = Own(f, parent);
        var rule = f.RuleGrants.GetValueOrDefault(form) ?? (parent is null ? null : f.RuleGrants.GetValueOrDefault(parent));

        bool adminOnly = AppliesTo(f, RuleCodes.MasterMaintenance, form, parent), administration = AppliesTo(f, RuleCodes.Administration, form, parent);
        if (adminOnly || administration)
        {
            if (Automatic(f, form, parent) is { } role) return new Decision(true, true, role);
            if (rule is not null) return own == No ? new Decision(false, false, "Individually denied") : new Decision(true, false, $"From rule: {rule}");
            if (adminOnly) return new Decision(false, true, "ADMIN users only (Rule 10)");
            if (!f.IsMdm || !f.AdministrationGranted) return new Decision(false, true, "ADMIN, or MDM with Administration access (Rule 11)");
            return own == No ? new Decision(false, false, "Individually denied") : new Decision(true, false, "MDM with Administration access (Rule 11)");
        }

        if (Automatic(f, form, parent) is { } why) return new Decision(true, true, why);
        if ((f.Restrictions.TryGetValue(form, out var inGroup) || (parent is not null && f.Restrictions.TryGetValue(parent, out inGroup))) && !inGroup)
            return new Decision(false, true, "Group restricted (not a member)");
        if (own == No) return new Decision(false, false, "Individually denied");
        if (own == Yes) return new Decision(true, false, "Individually granted");
        if (rule is not null) return new Decision(true, false, $"From rule: {rule}");
        return f.GroupGrants.Contains(form) || (parent is not null && f.GroupGrants.Contains(parent)) ? new Decision(true, false, "From group") : new Decision(false, false, "No access");
    }

    /// <summary>
    /// Button of the NFA Approval cards: individual setting → custom rule, group or role (Rules 3 and 4) → Rule 2. While Rule 2 is inactive or lists no button,
    /// every approver has all buttons; otherwise only the listed ones. The SME button is never part of Rule 2: it needs Rule 3, a rule, a group or a setting.
    /// </summary>
    private static Decision DecideButton(AccessFacts f, string button)
    {
        var sme = button.Equals(ApprovalButtons.Sme, StringComparison.OrdinalIgnoreCase);
        var own = Own(f, button);
        if (own == No) return new Decision(false, false, "Individually denied");
        if (own == Yes) return new Decision(true, false, "Individually granted");
        if (f.RuleGrants.TryGetValue(button, out var rule) || (sme && f.RuleGrants.TryGetValue(RuleCodes.SmeButton, out rule))) return new Decision(true, false, $"From rule: {rule}");
        if (f.GroupGrants.Contains(button)) return new Decision(true, false, "From group");
        if (f.SmeInitiator && Items(f, RuleCodes.SmeInitiator).Contains(button)) return new Decision(true, false, "SME initiator (Rule 3)");
        if (f.SmeFlag && Items(f, RuleCodes.SmeReview).Contains(button)) return new Decision(true, false, "SME (Rule 4)");
        if (sme) return new Decision(false, false, "Needs SME Initiator = Yes (Rule 3), a rule or a grant");
        var listed = Items(f, RuleCodes.NfaApproval).Where(ApprovalButtons.Is).ToList();
        if (listed.Count == 0 || f.RulesOff.Contains(RuleCodes.NfaApproval)) return new Decision(true, false, "With NFA Approval");
        return listed.Contains(button, StringComparer.OrdinalIgnoreCase) ? new Decision(true, false, "NFA Approval (Rule 2)") : new Decision(false, false, "Not part of Rule 2");
    }

    private static int Own(AccessFacts f, string form) => f.Individual.TryGetValue((form, AccessType), out var v) ? v : 0;

    private static IReadOnlySet<string> Items(AccessFacts f, string code) =>
        f.RuleItems.TryGetValue(code, out var set) ? set : RuleCodes.DefaultItems.TryGetValue(code, out var def) ? def : new HashSet<string>();

    private static bool AppliesTo(AccessFacts f, string code, string form, string? parent) =>
        !f.RulesOff.Contains(code) && Items(f, code) is var set && (set.Contains(form) || (parent is not null && set.Contains(parent)));

    private static string? Automatic(AccessFacts f, string form, string? parent)
    {
        bool In(string code) => Items(f, code) is var set && (set.Contains(form) || (parent is not null && set.Contains(parent)));
        if (f.IsApprover && In(RuleCodes.NfaApproval)) return "Approver (Rule 2)";
        if (f.SmeInitiator && In(RuleCodes.SmeInitiator)) return "SME initiator (Rule 3)";
        if (f.SmeFlag && In(RuleCodes.SmeReview)) return "SME (Rule 4)";
        if (f.HasSmeReviews && form.Equals(Forms.SmeReview, StringComparison.OrdinalIgnoreCase)) return "SME review assigned or requested";
        if (f.HasPeerReviews && form.Equals(Forms.PeerReview, StringComparison.OrdinalIgnoreCase)) return "Review assigned or requested";
        return null;
    }
}
