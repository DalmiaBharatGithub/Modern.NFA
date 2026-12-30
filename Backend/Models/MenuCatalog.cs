namespace NFA.Api.Models;

/// <summary>One entry of the permission tree. Parent = form whose permission applies while this entry has no setting of its own.</summary>
public sealed record MenuEntry(string Form, string Label, string? Parent = null, bool Button = false);
public sealed record MenuNode(string Key, string Label, IReadOnlyList<MenuEntry> Entries);

/// <summary>Buttons of the NFA Approval cards. They are kept like forms, so that rules, groups and individual settings work in the same way.</summary>
public static class ApprovalButtons
{
    public const string Approve = "nfaApproval-approve", ReApprove = "nfaApproval-reapprove", Forward = "nfaApproval-forward", Return = "nfaApproval-return",
        Reject = "nfaApproval-reject", Review = "nfaApproval-review", Activity = "nfaApproval-activity", Clarification = "nfaApproval-clarification",
        Files = "nfaApproval-files", Collaboration = "nfaApproval-collaboration", Sme = "nfaApproval-sme", Tsm = "nfaApproval-tsm";

    public static readonly IReadOnlyList<MenuEntry> All =
    [
        new(Approve, "Approve", Button: true), new(ReApprove, "Re-Approve", Button: true), new(Forward, "Forward", Button: true), new(Return, "Return", Button: true),
        new(Reject, "Reject", Button: true), new(Review, "Review", Button: true), new(Activity, "Activity", Button: true), new(Clarification, "Clarification", Button: true),
        new(Files, "Files", Button: true), new(Collaboration, "Collaboration", Button: true), new(Sme, "SME Review", Button: true), new(Tsm, "TSM", Button: true),
    ];
    public static bool Is(string form) => All.Any(b => b.Form.Equals(form, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The menus and submenus of the website, in the order of the side menu (Frontend/src/config/menuConfig.js), with the buttons of NFA Approval.
/// Used by the Rules and Authorisation screens.
/// </summary>
public static class MenuCatalog
{
    private static readonly string[] MasterMenu = ["business", "operating-units", "function-group", "functions", "lines", "region", "designation",
        "user-type", "doctyp", "forms", "menu-group", "mail-templates", "mail-recipient-info", "hr4u-recipients"];

    public static readonly IReadOnlyList<MenuNode> Menus =
    [
        new("general", "General NFA", [new(Forms.MfgCapex, "CAPEX NFA"), new(Forms.MfgOpex, "OPEX NFA")]),
        new("commercial", "Commercial NFA", [new(Forms.PackingBag, "Packing Bag"), new(Forms.FuelProc, "Fuel & Coal"), new(Forms.CommercialService, "Commercial Service"), new(Forms.RawMaterial, "Raw Material")]),
        new("custom", "Custom NFA", [new(Forms.CustomDocument, "Custom NFA")]),
        new("approval", "NFA Approval", [new(Forms.Approval, "NFA Approval (page)"), .. ApprovalButtons.All]),
        new("review", "Peer Review", [new(Forms.PeerReview, "Peer Review")]),
        new("sme-review", "SME Review", [new(Forms.SmeReview, "SME Review")]),
        new("reports", "Reports", [new(Forms.Reports, "NFA Register"), new(Forms.ActivityLog, "Activity Log")]),
        new("find", "Find NFA", [new(Forms.Logs, "Find NFA")]),
        new("master-maintenance", "Master Maintenance",
            [new(Forms.Masters, "All master tables"), .. MasterMenu.Select(k => new MenuEntry(Forms.MasterTable(k), MasterTableDef.All[k].Title, Forms.Masters))]),
        // Own menu, same access as Administration: the pages follow User Maintenance.
        new("employee-sync", "Employee Sync",
            [new(Forms.SyncUser, "Sync Data", Forms.Users), new(Forms.MissingEmployees, "Missing Data", Forms.Users), new(Forms.DiscrepancyReport, "Discrepancy Data", Forms.Users), new(Forms.SyncErrors, "Sync Error", Forms.Users)]),
        new("admin", "Administration",
            [new(Forms.Users, "User Maintenance"), new(Forms.Authorisation, "Authorisation", Forms.Users), new(Forms.Rules, "Rules"), new(Forms.Scheduler, "Scheduler", Forms.Users),
             new(Forms.Routing, "Release Strategy"), new(Forms.ReleaseAllocation, "Release Allocation", Forms.Routing), new(Forms.Separation, "Separation")]),
    ];

    private static readonly Dictionary<string, MenuEntry> ByForm = Menus.SelectMany(m => m.Entries).ToDictionary(e => e.Form, StringComparer.OrdinalIgnoreCase);

    public static MenuEntry? Find(string form) => ByForm.GetValueOrDefault(form);
    public static IEnumerable<MenuEntry> Entries => ByForm.Values;

    /// <summary>Form whose permission this one follows (authorisation → User Maintenance, a master table → Master Maintenance).</summary>
    public static string? ParentOf(string form) =>
        ByForm.TryGetValue(form, out var e) ? e.Parent
        : !form.Equals(Forms.Masters, StringComparison.OrdinalIgnoreCase) && Forms.IsMasterMaintenance(form) ? Forms.Masters : null;

    /// <summary>Administration and Master Maintenance: only an ADMIN user puts them into a rule or gives such a rule to a user.</summary>
    public static bool IsProtected(string form) => Forms.IsAdministration(form) || Forms.IsMasterMaintenance(form);
}
