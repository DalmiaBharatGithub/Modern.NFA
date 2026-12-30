namespace NFA.Api.Models;

/// <summary>NFA_FOR_APPROVAL.NFA_ACTION_FLAG values used by the legacy application.</summary>
public static class DocStatus
{
    public const int Draft = 0;
    public const int Submitted = 1;      // pending with approver
    public const int Approved = 2;       // approved at this level
    public const int Rejected = 5;
    public const int Returned = 7;       // logs: NFA_CHANGE_MODE > 0
    public const int FinalApproved = 9;
}

/// <summary>Document status codes passed to CREATE_NFA_MASTER / UPDATE_NFA_MASTER (legacy executeSave).</summary>
public static class SaveMode
{
    public const int NewDraft = 0;
    public const int NewSubmit = 1;
    public const int UpdateDraft = 3;
    public const int UpdateSubmit = 4;
}

/// <summary>Legacy form ids (NFA_USER_AUTHORISATION.NUA_FORM_ID / page class names).</summary>
public static class Forms
{
    public const string Compose = "F1311461518131";
    public const string PackingBag = "packingBag";
    public const string FuelProc = "fuelproc";
    public const string CommercialService = "commercialService";
    public const string RawMaterial = "CommercialRawMaterial";
    public const string Approval = "nfaApproval";
    public const string PeerReview = "mpReview";
    public const string Logs = "logs";
    public const string Users = "mentuser";
    public const string Routing = "routing";
    /// <summary>Master Maintenance (designations, lines) – MDM only.</summary>
    public const string Masters = "masters";
    /// <summary>General NFA split into Manufacturing (Capex) / (Opex) – NFA type 1 / 2 of the compose screen.</summary>
    public const string MfgCapex = "mfgCapex";
    public const string MfgOpex = "mfgOpex";
    /// <summary>Approvers about to separate (last working day) with pending documents.</summary>
    public const string Separation = "separation";
    /// <summary>NFA reports (NFA Register). Find NFA keeps the legacy id "logs".</summary>
    public const string Reports = "reports";
    public const string ActivityLog = "activityLog";
    /// <summary>SME Review – opened by NUM_SME_FLAG (Rule 4), separate from Peer Review.</summary>
    public const string SmeReview = "smeReview";
    /// <summary>Custom NFA (was Custom Capex / Custom Document) – the compose screen with a creator-chosen approver route.</summary>
    public const string CustomDocument = "customDocument";
    /// <summary>Rule Management: menu rules and Operating Unit access.</summary>
    public const string Rules = "rules";
    /// <summary>Submenus of Administration that follow User Maintenance / Release Strategy until they get their own setting.</summary>
    public const string Authorisation = "authorisation", SyncUser = "syncUser", MissingEmployees = "missingEmployees", DiscrepancyReport = "discrepancyReport", SyncErrors = "syncErrors", Scheduler = "scheduler", ReleaseAllocation = "releaseAllocation";
    /// <summary>Form id of one master table; follows "masters" until it has its own setting.</summary>
    public static string MasterTable(string key) => "master-" + key;

    public static readonly string[] Commercial = [PackingBag, FuelProc, CommercialService, RawMaterial];
    public static readonly string[] All = [Compose, PackingBag, FuelProc, CommercialService, RawMaterial, Approval, PeerReview, Logs, Users, Routing];

    /// <summary>Every form id the menu can show (menu visibility check).</summary>
    public static readonly string[] Menu = [MfgCapex, MfgOpex, PackingBag, FuelProc, CommercialService, RawMaterial, Approval, PeerReview, Logs, Users, Routing, Masters, Separation,
        Reports, ActivityLog, SmeReview, CustomDocument, Rules, Authorisation, SyncUser, MissingEmployees, DiscrepancyReport, SyncErrors, Scheduler, ReleaseAllocation, .. MasterTableDef.All.Keys.Select(MasterTable)];

    /// <summary>Rule 11 – ADMIN users and MDM users with Administration access.</summary>
    public static readonly string[] Administration = [Users, Routing, Separation, Rules, Authorisation, SyncUser, MissingEmployees, DiscrepancyReport, SyncErrors, Scheduler, ReleaseAllocation];
    public static bool IsAdministration(string form) => Administration.Contains(form, StringComparer.OrdinalIgnoreCase);

    /// <summary>Rule 10 – ADMIN users only ("masters", the per-table entries "master-…" and the legacy "mm4col").</summary>
    public static bool IsMasterMaintenance(string form) =>
        form.Equals(Masters, StringComparison.OrdinalIgnoreCase) || form.StartsWith("master-", StringComparison.OrdinalIgnoreCase)
        || form.Equals("mm4col", StringComparison.OrdinalIgnoreCase);

    /// <summary>Compose screen NFA type (NFA_DOCTYP_MST code) → form id that grants it.</summary>
    public static string? ComposeFormFor(int nfaType) => nfaType switch { 1 => MfgCapex, 2 => MfgOpex, _ => null };
}

/// <summary>NFA_ATTACHEMENTS.NA_TYPE (NFA_FILE_TYPE).</summary>
public static class AttachmentType
{
    public const int Attachment = 0;
    public const int PeerAttachment = 5;
    public const int ReplyAttachment = 7;
}
