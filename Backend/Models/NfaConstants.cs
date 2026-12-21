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

    public static readonly string[] Commercial = [PackingBag, FuelProc, CommercialService, RawMaterial];
    public static readonly string[] All = [Compose, PackingBag, FuelProc, CommercialService, RawMaterial, Approval, PeerReview, Logs, Users, Routing];

    /// <summary>Every form id the menu can show (menu visibility check).</summary>
    public static readonly string[] Menu = [MfgCapex, MfgOpex, PackingBag, FuelProc, CommercialService, RawMaterial, Approval, PeerReview, Logs, Users, Routing, Masters, Separation];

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
