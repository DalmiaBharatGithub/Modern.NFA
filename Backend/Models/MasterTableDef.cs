namespace NFA.Api.Models;

/// <summary>One editable/display column of a master table. Type: text | memo | int | decimal.</summary>
public sealed record MasterColumn(string Name, string Label, string Type = "text",
    bool Required = false, int MaxLen = 0, bool Editable = true, bool InList = true);

/// <summary>
/// Whitelisted definition of a master table the generic maintenance screens can edit. Only tables listed here can be
/// touched, and only the columns named here; everything else in the service is parameterised. 1 = Active, 2 = Inactive.
/// </summary>
public sealed record MasterTableDef(
    string Key, string Table, string Pk, bool PkIdentity, string Title,
    string? ActiveCol, MasterColumn[] Columns, string[] Audit, string? OrderBy = null)
{
    /// <summary>Virtual column describing the primary key when the user supplies it (non-identity tables).</summary>
    public MasterColumn PkColumn => new(Pk, PkLabel, "int", Required: true, Editable: true, InList: true);
    public string PkLabel => "Code";

    /// <summary>Columns shown in the Add/Edit form metadata (includes the PK as an editable field for non-identity tables).</summary>
    public IEnumerable<MasterColumn> ColumnsForForm() =>
        PkIdentity ? Columns : new[] { PkColumn }.Concat(Columns);

    public static readonly IReadOnlyDictionary<string, MasterTableDef> All =
        new Dictionary<string, MasterTableDef>(StringComparer.OrdinalIgnoreCase)
        {
            ["business"] = new("business", "NFA_BUSINESS", "NB_CODE", true, "Business", "NB_ACTIVE",
                new[] { new MasterColumn("NB_DESC", "Business Name", "text", Required: true, MaxLen: 50) },
                [], "NB_DESC"),

            ["designation"] = new("designation", "NFA_DESIGNATION", "ND_CODE", false, "Designation", "ND_ACTIVE",
                new[] { new MasterColumn("ND_DESC", "Designation", "text", Required: true, MaxLen: 100) },
                [], "ND_DESC"),

            ["doctyp"] = new("doctyp", "NFA_DOCTYP_MST", "NDM_CODE", true, "Document Type", "NDM_ACTIVE",
                new[]
                {
                    new MasterColumn("NDM_DESC", "Description", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NDM_INITIALS", "Initials", "text", MaxLen: 5),
                    new MasterColumn("NDM_INITIALS_FLAG", "Initials Flag", "int"),
                }, [], "NDM_DESC"),

            // NOTE: NFA_DOCUMENT_TYPE DDL was not supplied; NDT_CODE assumed IDENTITY. Flip PkIdentity to false if it is user-entered.
            ["document-type"] = new("document-type", "NFA_DOCUMENT_TYPE", "NDT_CODE", true, "NFA Document Type", "NDT_ACTIVE",
                new[]
                {
                    new MasterColumn("NDT_DESC", "Description", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NDT_CUSTOM_NFA", "Custom NFA (1 = Yes)", "int"),
                    new MasterColumn("NDT_DOA_FLAG", "DOA Flag", "int"),
                    new MasterColumn("NDT_DOCUMENT_NUMBER", "Document Number Prefix", "text", MaxLen: 50),
                    new MasterColumn("NDT_FIELD", "Field", "text", MaxLen: 100),
                    new MasterColumn("NDT_FIELD_VALUE", "Field Value", "text", MaxLen: 100),
                }, [], "NDT_DESC"),

            ["forms"] = new("forms", "NFA_FORMS", "NFA_FORM_CODE", true, "Forms", "NFA_FORM_ACTIVE",
                new[]
                {
                    new MasterColumn("NFA_FORM_NAME", "Form Name", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NFA_MENU_NAME", "Menu Name", "text", MaxLen: 50),
                    new MasterColumn("NFA_FORM_DESCRIPTION", "Description", "memo"),
                }, [], "NFA_FORM_NAME"),

            ["functions"] = new("functions", "NFA_FUNCTIONS", "NF_CODE", false, "Functions", "NF_ACTIVE",
                new[]
                {
                    new MasterColumn("NF_DESC", "Function", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NF_FUNCTION_HRNM", "HR Name / Mapping", "memo"),
                }, [], "NF_DESC"),

            // Lines are maintained from NFA_LINE_MASTER (NLM_*). NLM_OU is the operating unit (a select on the UI).
            // NLM_CODE is IDENTITY (auto-generated). Plant is not maintained here.
            ["lines"] = new("lines", "NFA_LINE_MASTER", "NLM_CODE", true, "Lines", "NLM_ACTIVE",
                new[]
                {
                    new MasterColumn("NLM_DESC", "Line", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NLM_OU", "Operating Units", "int"),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"], "NLM_DESC"),

            ["mail-templates"] = new("mail-templates", "NFA_MAIL_TEMPLATES", "NMT_CODE", true, "Mail Templates", null,
                new[]
                {
                    new MasterColumn("NMT_ACTION", "Action", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NMT_RECEIPENT_TO", "Recipient To", "text", MaxLen: 50),
                    new MasterColumn("NMT_RECEIPENT_CC", "Recipient CC", "text", MaxLen: 50),
                    new MasterColumn("NMT_MAIL_BODY", "Mail Body", "memo"),
                }, ["CR_LOGIN", "CR_DATE"], "NMT_ACTION"),

            // Recipient categories for mail templates (view-only on the UI). NMRI_DESC must equal a NotificationService key.
            ["mail-recipient-info"] = new("mail-recipient-info", "NFA_MAIL_RECIPIENT_INFO", "NMRI_CODE", true, "Mail Recipient Info", null,
                new[]
                {
                    new MasterColumn("NMRI_DESC", "Category", "text", Required: true, MaxLen: 100),
                    new MasterColumn("NMRI_INFORMATION", "Used For", "memo"),
                }, [], "NMRI_CODE"),

            ["menu-group"] = new("menu-group", "NFA_MENU_GROUP", "NMG_CODE", true, "Menu Group", null,
                new[]
                {
                    new MasterColumn("NMG_DESC", "Description", "text", Required: true, MaxLen: 200),
                    new MasterColumn("NMG_POSITION", "Position", "int"),
                    new MasterColumn("NMG_ICON", "Icon", "text", MaxLen: 200),
                    new MasterColumn("NMG_URL", "URL", "text", MaxLen: 50),
                }, [], "NMG_POSITION"),

            ["operating-units"] = new("operating-units", "NFA_OPERATING_UNITS", "NOU_CODE", true, "Operating Units", "NOU_ACTIVE",
                new[]
                {
                    new MasterColumn("NOU_OU_DESC", "Operating Unit", "text", Required: true, MaxLen: 25),
                    new MasterColumn("NOU_BUSINESS", "Business Code", "int"),
                    new MasterColumn("NOU_PLANT_NONPLANT", "Plant / Non-Plant", "int"),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"], "NOU_OU_DESC"),

            ["pr-group"] = new("pr-group", "NFA_PR_GROUP", "NG_PK_ID", true, "PR Group", "NPG_ACTIVE",
                new[]
                {
                    new MasterColumn("NPG_CODE", "PR Group Code", "int", Required: true),
                    new MasterColumn("NPG_DESC", "Code (3)", "text", MaxLen: 3),
                    new MasterColumn("NPG_DESC2", "Description", "text", MaxLen: 250),
                    new MasterColumn("NPG_GROUP_NAME", "Function Code", "int"),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"], "NPG_CODE"),

            ["region"] = new("region", "NFA_REGION", "NR_CODE", false, "Region", "NR_ACTIVE",
                new[] { new MasterColumn("NR_DESC", "Region", "text", Required: true, MaxLen: 50) },
                [], "NR_DESC"),

            // NOTE: NFA_USER_TYPE DDL was not supplied; NUT_CODE assumed user-entered (not IDENTITY). Flip PkIdentity to true if it is IDENTITY.
            // NUT_ACTIVE is required for the grid Active/Deactivate toggle — add it with script 19 if the column does not exist.
            ["user-type"] = new("user-type", "NFA_USER_TYPE", "NUT_CODE", false, "User Type", "NUT_ACTIVE",
                new[]
                {
                    new MasterColumn("NUT_DESC", "User Type", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NUT_APPROVER_FLAG", "Approver (1 = Yes)", "int"),
                }, [], "NUT_DESC"),
        };
}
