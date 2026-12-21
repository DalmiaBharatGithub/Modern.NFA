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

    /// <summary>Column names in employee_master (same in MySQL and MSSQL). Leave a column empty if it does not exist.</summary>
    public EmployeeMasterColumns Columns { get; set; } = new();

    // ---- Pre-filled values in the New User form after Import ----
    /// <summary>Used when the HR4U business / unit / department / designation text does not match an NFA master description.</summary>
    public int DefaultBusiness { get; set; }
    public int DefaultOperatingUnit { get; set; }
    public int DefaultPrGroup { get; set; }
    public int DefaultDesignation { get; set; }
    /// <summary>NFA_USER_TYPE code pre-selected for imported users (0 = administrator selects).</summary>
    public int DefaultUserType { get; set; }
}

public sealed class EmployeeMasterColumns
{
    /// <summary>Unique employee key in employee_master (MERGE key of the MSSQL copy).</summary>
    public string EmployeeCode { get; set; } = "emp_code";
    public string Email { get; set; } = "email";
    public string Name { get; set; } = "emp_name";
    /// <summary>Domain login (sAMAccountName). Empty = part of the e-mail before '@' (legacy rule).</summary>
    public string Login { get; set; } = string.Empty;
    public string Business { get; set; } = "business";
    public string OperatingUnit { get; set; } = "unit";
    public string Department { get; set; } = "department";
    public string Designation { get; set; } = "designation";
    /// <summary>Last-change timestamp. Empty = every sync pulls the full table.</summary>
    public string UpdatedOn { get; set; } = "updated_on";
    /// <summary>Separation / last working day. Used to flag approvers about to separate.</summary>
    public string LastWorkingDate { get; set; } = "last_working_date";
}
