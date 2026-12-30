namespace NFA.Api.Models;

/// <summary>
/// HR4U employee master (MySQL: nintex_workflow.employee_master) copied into an MSSQL table of the same structure (MirrorTable).
/// Columns are matched by name; MSSQL columns missing in MySQL keep their default.
/// - Sync: rows with updated_on &gt; CURRENT_DATE - LookbackDays, plus rows not yet present in MirrorTable.
/// - User Maintenance → Import from HR4U: search + pre-filled New User form (no automatic insert at login).
/// The MySQL connection string is ConnectionStrings:{ConnectionStringName} – keep the password in user-secrets / environment in production.
/// </summary>
public sealed class EmployeeMasterOptions
{
    public const string Section = "EmployeeMaster";

    /// <summary>false = "Import from HR4U" search is switched off.</summary>
    public bool Enabled { get; set; } = true;
    public string ConnectionStringName { get; set; } = "NintexDb";
    /// <summary>Table (optionally schema.table) in the MySQL database.</summary>
    public string Table { get; set; } = "employee_master";
    public int CommandTimeoutSeconds { get; set; } = 60;

    /// <summary>MSSQL copy of employee_master (schema.table, same column names as MySQL).</summary>
    public string MirrorTable { get; set; } = "dbo.employee_master";
    /// <summary>MSSQL-only column, DEFAULT GETDATE(); set to GETDATE() again when a synced row changes. Empty = none.</summary>
    public string SyncDateColumn { get; set; } = "NFA_SYNC_ON";

    // ---- Background sync MySQL employee_master -> MirrorTable ----
    public bool SyncEnabled { get; set; } = true;
    /// <summary>Minutes between sync runs (first run StartupDelaySeconds after the API starts).</summary>
    public int SyncIntervalMinutes { get; set; } = 60;
    public int StartupDelaySeconds { get; set; } = 30;
    /// <summary>updated_on &gt; CURRENT_DATE - LookbackDays.</summary>
    public int LookbackDays { get; set; } = 1;

    /// <summary>
    /// E-mail domains whose employees are synchronised and exported. A name without a dot matches any part of the domain
    /// ("dalmiabharat" = dalmiabharat.com, mail.dalmiabharat.com …).
    /// </summary>
    public string[] AllowedEmailDomains { get; set; } = ["dalmiabharat", "dalmiacement"];
    /// <summary>
    /// All rows are read again after this number of hours and with the first run after a start, so a change is not lost when the synchronisation did not run
    /// for a while or HR4U did not set updated_on. 0 = only changed and missing rows.
    /// </summary>
    public int FullReadHours { get; set; } = 24;

    /// <summary>Values of the status column that mean "active employee" (case-insensitive). Other words count as active unless they say that the employee has left.</summary>
    public string[] ActiveStatusValues { get; set; } = ["active", "a", "1", "y", "yes", "true", "working", "confirmed", "probation"];

    /// <summary>Column names in employee_master (same in MySQL and MSSQL). Leave a column empty if it does not exist.</summary>
    public EmployeeMasterColumns Columns { get; set; } = new();

    /// <summary>After each sync, NFA_USER_MASTER is updated from employee_master and new employees are added (<see cref="Services.EmployeeUserSyncService"/>).</summary>
    public bool UpdateUserMaster { get; set; } = true;
    /// <summary>Number of error files of the synchronisation that are kept (folder HR4U below AppLogging:FilePath).</summary>
    public int IssueFilesKept { get; set; } = 60;

    // ---- Pre-filled values in the New User form after Import ----
    /// <summary>Used when the HR4U business / unit / department / designation text does not match an NFA master description.</summary>
    public int DefaultBusiness { get; set; }
    public int DefaultOperatingUnit { get; set; }
    public int DefaultPrGroup { get; set; }
    public int DefaultDesignation { get; set; }
    /// <summary>NFA_USER_TYPE code of new users. 0 = the type with the name <see cref="DefaultUserTypeName"/>. ADMIN is never used.</summary>
    public int DefaultUserType { get; set; }
    /// <summary>NFA_USER_TYPE.NUT_DESC of new users, when no code is set.</summary>
    public string DefaultUserTypeName { get; set; } = "Regular User";
}

public sealed class EmployeeMasterColumns
{
    /// <summary>
    /// Unique employee key in employee_master (MERGE key of the MSSQL copy). When a table does not have this column, the first existing
    /// one of <see cref="EmployeeCodeAliases"/> is used, because the MySQL and MSSQL tables spell it differently.
    /// </summary>
    public string EmployeeCode { get; set; } = "emp_code";
    public static readonly string[] EmployeeCodeAliases = ["employee_id", "emmployee_id", "emp_code", "employee_code", "emp_id"];
    /// <summary>Employment status column. Empty = the first existing one of <see cref="StatusAliases"/>.</summary>
    public string Status { get; set; } = string.Empty;
    public static readonly string[] StatusAliases = ["status", "emp_status", "employee_status", "employment_status", "active_status", "is_active", "active"];

    /// <summary>The employee key column that exists in <paramref name="available"/>; null when there is none.</summary>
    public string? CodeColumnIn(IEnumerable<string> available)
    {
        var set = available.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return EmployeeCodeAliases.Prepend(EmployeeCode).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && set.Contains(c));
    }

    public string? StatusColumnIn(IEnumerable<string> available)
    {
        var set = available.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return StatusAliases.Prepend(Status).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && set.Contains(c));
    }
    public string Email { get; set; } = "email_id";
    public string Name { get; set; } = "emp_name";
    /// <summary>Domain login (sAMAccountName). Empty = part of the e-mail before '@' (legacy rule).</summary>
    public string Login { get; set; } = string.Empty;
    /// <summary>→ NFA_BUSINESS.NB_DESC</summary>
    public string Business { get; set; } = "business_unit_name";
    /// <summary>→ NFA_LINE_MASTER.NLM_DESC, for units with NFA_OPERATING_UNITS.NOU_MULTI_LINE above 0 (Line 1, Line 2, Line 3, Mines)</summary>
    public string Line { get; set; } = "line_name";
    /// <summary>→ NFA_OPERATING_UNITS.NOU_OU_DESC</summary>
    public string OperatingUnit { get; set; } = "OU";
    /// <summary>→ NFA_FUNCTIONS.NF_FUNCTION_HRNM, of which NF_GROUP is stored</summary>
    public string Department { get; set; } = "department";
    /// <summary>→ NFA_DESIGNATION.ND_DESC</summary>
    public string Designation { get; set; } = "designation";
    /// <summary>Job of the employee, shown in the account menu of the website.</summary>
    public string Job { get; set; } = "job";
    /// <summary>Last-change timestamp. Not in the table = every sync pulls the full table.</summary>
    public string UpdatedOn { get; set; } = "updated_on";
    /// <summary>Creation timestamp of the HR4U record, for the report "Missing Employees". Not in the table = the report uses the change date only.</summary>
    public string CreatedOn { get; set; } = "created_on";
    /// <summary>Separation / last working day. Used to flag approvers about to separate.</summary>
    public string LastWorkingDate { get; set; } = "last_working_date";

    /// <summary>
    /// The same settings with the column names that really exist in a table: the configured name, else a known other spelling, else empty.
    /// A query built from the result never fails with "invalid column name" when HR4U and the SQL Server copy differ.
    /// </summary>
    public EmployeeMasterColumns ResolveIn(IEnumerable<string> available)
    {
        var names = available.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        string Pick(string configured, params string[] aliases) =>
            string.IsNullOrWhiteSpace(configured) && aliases.Length == 0 ? string.Empty
            : aliases.Prepend(configured.Trim()).Where(names.ContainsKey).Select(n => names[n]).FirstOrDefault() ?? string.Empty;
        return new EmployeeMasterColumns
        {
            EmployeeCode = CodeColumnIn(names.Values) is { } code ? names[code] : string.Empty,
            Status = StatusColumnIn(names.Values) is { } status ? names[status] : string.Empty,
            Email = Pick(Email, "email_id", "email", "official_email", "email_address", "emp_email", "mail_id", "mail"),
            Name = Pick(Name, "emp_name", "employee_name", "full_name", "display_name", "name", "first_name"),
            Login = Pick(Login),
            Business = Pick(Business, "business_unit_name", "business", "business_unit", "business_name"),
            Line = Pick(Line, "line_name", "line"),
            OperatingUnit = Pick(OperatingUnit, "OU", "ou_name", "operating_unit", "operating_unit_name", "unit", "unit_name"),
            Department = Pick(Department, "department", "department_name", "dept_name", "dept"),
            Designation = Pick(Designation, "designation", "designation_name"),
            Job = Pick(Job, "job", "job_name", "job_title"),
            UpdatedOn = Pick(UpdatedOn, "updated_on", "updated_at", "modified_on", "modified_date"),
            CreatedOn = Pick(CreatedOn, "created_on", "created_at", "created_date", "creation_date", "create_date", "created", "insert_date", "inserted_on"),
            LastWorkingDate = Pick(LastWorkingDate, "last_working_date", "last_working_day", "relieving_date", "date_of_leaving"),
        };
    }
}
