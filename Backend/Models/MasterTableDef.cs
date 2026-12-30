namespace NFA.Api.Models;

/// <summary>One editable/display column of a master table. Type: text | memo | int | decimal.</summary>
public sealed record MasterColumn(string Name, string Label, string Type = "text",
    bool Required = false, int MaxLen = 0, bool Editable = true, bool InList = true);

/// <summary>
/// Whitelisted definition of a master table the generic maintenance screens can edit. Only tables listed here can be
/// touched, and only the columns named here; everything else in the service is parameterised. 1 = Active, InactiveValue (2, for departments 0) = Inactive.
/// </summary>
public sealed record MasterTableDef(
    string Key, string Table, string Pk, bool PkIdentity, string Title,
    string? ActiveCol, MasterColumn[] Columns, string[] Audit, bool PkGenerated = false, int InactiveValue = 2)
{
    /// <summary>Virtual column describing the primary key when the user supplies it (non-identity tables).</summary>
    public MasterColumn PkColumn => new(Pk, PkLabel, "int", Required: true, Editable: true, InList: true);
    public string PkLabel => "Code";

    /// <summary>Columns shown in the Add/Edit form metadata (includes the PK as an editable field for non-identity tables).</summary>
    public IEnumerable<MasterColumn> ColumnsForForm() =>
        PkIdentity || PkGenerated ? Columns : new[] { PkColumn }.Concat(Columns);

    public static readonly IReadOnlyDictionary<string, MasterTableDef> All =
        new Dictionary<string, MasterTableDef>(StringComparer.OrdinalIgnoreCase)
        {
            ["business"] = new("business", "NFA_BUSINESS", "NB_CODE", true, "Business", "NB_ACTIVE",
                new[] { new MasterColumn("NB_DESC", "Business Name", "text", Required: true, MaxLen: 50) },
                []),

            ["designation"] = new("designation", "NFA_DESIGNATION", "ND_CODE", false, "Designation", "ND_ACTIVE",
                new[] { new MasterColumn("ND_DESC", "Designation", "text", Required: true, MaxLen: 100) },
                []),

            ["doctyp"] = new("doctyp", "NFA_DOCTYP_MST", "NDM_CODE", true, "Document Type", "NDM_ACTIVE",
                new[]
                {
                    new MasterColumn("NDM_DESC", "Description", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NDM_INITIALS", "Initials", "text", MaxLen: 5),
                    new MasterColumn("NDM_INITIALS_FLAG", "Initials Flag", "int"),
                }, []),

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
                }, []),

            ["forms"] = new("forms", "NFA_FORMS", "NFA_FORM_CODE", true, "Forms", "NFA_FORM_ACTIVE",
                new[]
                {
                    new MasterColumn("NFA_FORM_NAME", "Form Name", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NFA_MENU_NAME", "Menu Name", "text", MaxLen: 50),
                    new MasterColumn("NFA_FORM_DESCRIPTION", "Description", "memo"),
                }, []),

            // Function groups (formerly PR groups). CFG_CODE is generated and is the value stored in users, release strategies and documents.
            ["function-group"] = new("function-group", "COMMON_FUNCTION_GROUP", "CFG_CODE", false, "Function Group", null,
                new[] { new MasterColumn("CFG_DESC", "Function Group", "text", Required: true, MaxLen: 50) }, [], PkGenerated: true),

            // Departments. NF_DESC is always CFG_DESC of the group (set by the service, not by the user).
            ["functions"] = new("functions", "NFA_FUNCTIONS", "NF_CODE", false, "Department", "NF_ACTIVE",
                new[]
                {
                    new MasterColumn("NF_GROUP", "Function Group", "int", Required: true),
                    new MasterColumn("NF_DESC", "Description", "text", MaxLen: 50),
                    new MasterColumn("NF_FUNCTION_HRNM", "Department (name in HR4U)", "text", Required: true, MaxLen: 250),
                    new MasterColumn("NF_ACTIVE", "Active (1 = Yes, 0 = No)", "int", Required: true),
                }, [], PkGenerated: true, InactiveValue: 0),

            // Mail recipients of the HR4U discrepancy report. NHR_OU: operating unit, 0 = universal recipient (all units).
            ["hr4u-recipients"] = new("hr4u-recipients", "NFA_HR4U_RECIPIENTS", "NHR_ID", true, "HR4U Report Recipients", "NHR_ACTIVE",
                new[]
                {
                    new MasterColumn("NHR_NAME", "Name", "text", Required: true, MaxLen: 100),
                    new MasterColumn("NHR_MAIL", "E-mail", "text", Required: true, MaxLen: 150),
                    new MasterColumn("NHR_OU", "Operating Unit (0 = all units)", "int", Required: true),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"]),

            // Lines are maintained from NFA_LINE_MASTER (NLM_*). NLM_OU is the operating unit (a select on the UI).
            // NLM_CODE is IDENTITY (auto-generated). Plant is not maintained here.
            ["lines"] = new("lines", "NFA_LINE_MASTER", "NLM_CODE", true, "Lines", "NLM_ACTIVE",
                new[]
                {
                    new MasterColumn("NLM_DESC", "Line", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NLM_OU", "Operating Units", "int"),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"]),

            ["mail-templates"] = new("mail-templates", "NFA_MAIL_TEMPLATES", "NMT_CODE", true, "Mail Templates", null,
                new[]
                {
                    new MasterColumn("NMT_ACTION", "Action", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NMT_RECEIPENT_TO", "Recipient To", "text", MaxLen: 50),
                    new MasterColumn("NMT_RECEIPENT_CC", "Recipient CC", "text", MaxLen: 50),
                    new MasterColumn("NMT_MAIL_BODY", "Mail Body", "memo"),
                }, ["CR_LOGIN", "CR_DATE"]),

            // Recipient categories for mail templates (view-only on the UI). NMRI_DESC must equal a NotificationService key.
            ["mail-recipient-info"] = new("mail-recipient-info", "NFA_MAIL_RECIPIENT_INFO", "NMRI_CODE", true, "Mail Recipient Info", null,
                new[]
                {
                    new MasterColumn("NMRI_DESC", "Category", "text", Required: true, MaxLen: 100),
                    new MasterColumn("NMRI_INFORMATION", "Used For", "memo"),
                }, []),

            ["menu-group"] = new("menu-group", "NFA_MENU_GROUP", "NMG_CODE", true, "Menu Group", null,
                new[]
                {
                    new MasterColumn("NMG_DESC", "Description", "text", Required: true, MaxLen: 200),
                    new MasterColumn("NMG_POSITION", "Position", "int"),
                    new MasterColumn("NMG_ICON", "Icon", "text", MaxLen: 200),
                    new MasterColumn("NMG_URL", "URL", "text", MaxLen: 50),
                }, []),

            ["operating-units"] = new("operating-units", "NFA_OPERATING_UNITS", "NOU_CODE", true, "Operating Units", "NOU_ACTIVE",
                new[]
                {
                    new MasterColumn("NOU_OU_DESC", "Operating Unit", "text", Required: true, MaxLen: 25),
                    new MasterColumn("NOU_BUSINESS", "Business Code", "int"),
                    new MasterColumn("NOU_PLANT_NONPLANT", "Plant / Non-Plant", "int"),
                    // Above 0: the HR4U synchronisation takes the line of the users of this unit from employee_master.line_name.
                    new MasterColumn("NOU_MULTI_LINE", "Multi Line (1 = Yes, 0 = No)", "int"),
                }, ["CR_DATE", "CR_USER", "CH_DATE", "CH_USER"]),

            ["region"] = new("region", "NFA_REGION", "NR_CODE", false, "Region", "NR_ACTIVE",
                new[] { new MasterColumn("NR_DESC", "Region", "text", Required: true, MaxLen: 50) },
                []),

            // NOTE: NFA_USER_TYPE DDL was not supplied; NUT_CODE assumed user-entered (not IDENTITY). Flip PkIdentity to true if it is IDENTITY.
            // NUT_ACTIVE is required for the grid Active/Deactivate toggle — add it with script 19 if the column does not exist.
            ["user-type"] = new("user-type", "NFA_USER_TYPE", "NUT_CODE", false, "User Type", "NUT_ACTIVE",
                new[]
                {
                    new MasterColumn("NUT_DESC", "User Type", "text", Required: true, MaxLen: 50),
                    new MasterColumn("NUT_APPROVER_FLAG", "Approver (1 = Yes)", "int"),
                }, []),
        };
}
