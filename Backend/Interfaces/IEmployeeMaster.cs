namespace NFA.Api.Interfaces;

/// <summary>
/// One HR4U employee: a row of MySQL nintex_workflow.employee_master or of its MSSQL copy (same structure).
/// Values = every column of the row by column name (raw values), used to copy the full row into MSSQL.
/// </summary>
public sealed record EmployeeMasterRecord(
    string EmployeeCode, long? EmployeeNumber, string Name, string Email, string? Login,
    string? Business, string? OperatingUnit, string? Department, string? Designation,
    DateTime? SourceUpdatedOn, IReadOnlyDictionary<string, object?> Values, string? Line = null, string? Job = null)
{
    /// <summary>"12345" -> 12345, "DBL012345" -> 12345 (matches NFA_USER_MASTER.NUM_USER_CODE).</summary>
    public static long? ParseCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (long.TryParse(raw.Trim(), out var n) && n > 0) return n;
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return digits.Length is > 0 and <= 18 && long.TryParse(digits, out n) && n > 0 ? n : null;
    }
}

/// <param name="Excluded">Inactive employees and other e-mail domains that were left out.</param>
/// <param name="Users">What happened in NFA_USER_MASTER; null when that step is switched off.</param>
public sealed record EmployeeSyncResult(int Pulled, int Inserted, int Updated, TimeSpan Duration, int Excluded = 0, UserSyncResult? Users = null);

/// <param name="IssueFile">Name of the error file, null when there was no problem.</param>
public sealed record UserSyncResult(int Checked, int Created, int Updated, int NotSaved, int Issues, string? IssueFile);

/// <summary>One line of the error file of a synchronisation.</summary>
/// <param name="Result">Created, Updated, Unchanged or Not saved.</param>
public sealed record Hr4uIssue(string EmployeeCode, string Name, string Email, string Result, string Field, string Hr4uValue, string Problem)
{
    /// <summary>NFA_OPERATING_UNITS code for the report per unit; 0 = unknown.</summary>
    public int OuId { get; init; }
    public string OuText { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
}

/// <summary>Second step of the synchronisation: employee_master → NFA_USER_MASTER. A problem with one employee never stops the others.</summary>
public interface IEmployeeUserSyncService
{
    /// <param name="leftOut">Employees that were not copied although their e-mail domain is allowed, with the reason; they are only reported.</param>
    Task<UserSyncResult> RunAsync(CancellationToken ct, IReadOnlyList<(EmployeeMasterRecord Employee, string Reason)>? leftOut = null);
}

/// <summary>Problems of the last synchronisation in the database, and the Excel report by mail (recipients: Rules 12 and 13, NFA_HR4U_RECIPIENTS).</summary>
public interface IHr4uDiscrepancyService
{
    /// <summary>Replaces the saved problems by those of this run.</summary>
    Task SaveAsync(IReadOnlyCollection<Hr4uIssue> issues, CancellationToken ct);
    /// <summary>The whole report as an Excel file.</summary>
    Task<(byte[] Content, string FileName)> WorkbookAsync(CancellationToken ct, int? onlyOu = null);
    /// <summary>The rows for the screens Discrepancy Report and Sync Error (notSaved = only employees that were not saved).</summary>
    Task<IReadOnlyList<NFA.Api.DTOs.Hr4uDiscrepancyDto>> ListAsync(int? onlyOu, bool notSaved, CancellationToken ct);
    /// <summary>One mail per operating unit to its recipients, and one with all units to the universal recipients. Returns the result text.</summary>
    Task<string> SendAsync(CancellationToken ct);
}

/// <summary>Error files of the synchronisation.</summary>
public interface IHr4uIssueLog
{
    /// <summary>Writes a file and returns its name; the newest file is used again when nothing has changed since then.</summary>
    string? Write(IReadOnlyCollection<Hr4uIssue> issues);
    IReadOnlyList<NFA.Api.DTOs.Hr4uIssueFileDto> List();
    byte[] Read(string name);
    bool Exists(string name);
}

/// <summary>Read-only access to HR4U (MySQL nintex_workflow.employee_master).</summary>
public interface IEmployeeMasterSource
{
    /// <summary>Rows with updated_on &gt; CURRENT_DATE - lookbackDays (all rows when no updated_on column is configured).</summary>
    Task<List<EmployeeMasterRecord>> GetChangedAsync(int lookbackDays, CancellationToken ct);
    Task<List<string>> GetAllCodesAsync(CancellationToken ct);
    Task<List<EmployeeMasterRecord>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct);
    Task<EmployeeMasterRecord?> FindByEmailAsync(string email, CancellationToken ct);
    /// <summary>Every employee (Excel export of all records).</summary>
    Task<List<EmployeeMasterRecord>> GetAllAsync(CancellationToken ct);
    /// <summary>Exact employee code, or e-mail / name containing the text.</summary>
    Task<List<EmployeeMasterRecord>> SearchAsync(string text, int max, CancellationToken ct);
    /// <summary>Employees whose record was created or modified in the period (both days included), at most <paramref name="max"/>. Tells which of the two dates HR4U has.</summary>
    Task<(List<EmployeeMasterRecord> Rows, string CreatedOn, string UpdatedOn)> GetByPeriodAsync(DateTime from, DateTime to, bool created, bool modified, int max, CancellationToken ct) => throw new NotSupportedException();
    /// <summary>First rows of the statement of <see cref="GetChangedAsync"/>, with the statement and the number of all rows.</summary>
    Task<(string Sql, int Total, List<EmployeeMasterRecord> Rows)> PreviewChangedAsync(int lookbackDays, int rows, CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>MSSQL copy of employee_master (EmployeeMaster:MirrorTable).</summary>
public interface IEmployeeMirrorStore
{
    Task<HashSet<string>> GetCodesAsync(CancellationToken ct);
    Task<EmployeeMasterRecord?> FindByEmailAsync(string email, CancellationToken ct);
    Task<EmployeeMasterRecord?> FindByCodeAsync(string employeeCode, CancellationToken ct);
    Task<List<EmployeeMasterRecord>> GetAllAsync(CancellationToken ct);
    Task<List<EmployeeMasterRecord>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct);
    Task<List<EmployeeMasterRecord>> SearchAsync(string text, int max, CancellationToken ct);
    /// <summary>The MERGE statement of <see cref="UpsertAsync"/> for the present columns of the table.</summary>
    Task<string> MergeSqlAsync(CancellationToken ct) => Task.FromResult(string.Empty);
    /// <summary>Inserts new rows, updates changed rows (SyncDateColumn = now). Returns counts.</summary>
    Task<(int Inserted, int Updated)> UpsertAsync(IReadOnlyCollection<EmployeeMasterRecord> rows, CancellationToken ct);
}

/// <summary>Copies HR4U MySQL rows into the MSSQL copy of employee_master.</summary>
public interface IEmployeeSyncService
{
    Task<EmployeeSyncResult> SyncAsync(CancellationToken ct);
    /// <summary>Pulls one employee by e-mail from MySQL into the MSSQL copy.</summary>
    Task<EmployeeMasterRecord?> SyncByEmailAsync(string email, CancellationToken ct);
}

/// <summary>User Maintenance → Import from HR4U.</summary>
public interface IEmployeeProvisioningService
{
    /// <summary>Read-only search of HR4U MySQL (nothing is saved); falls back to the MSSQL copy when MySQL is unreachable.</summary>
    Task<(IReadOnlyList<NFA.Api.DTOs.Hr4uEmployeeDto> Items, bool FromLocalCopy)> SearchAsync(string? text, CancellationToken ct);

    /// <summary>"Why is this employee missing?": follows one e-mail address from HR4U to NFA_USER_MASTER.</summary>
    Task<IReadOnlyList<NFA.Api.DTOs.Hr4uTraceStepDto>> TraceAsync(string? email, CancellationToken ct);

    /// <summary>"Download Search Results": copies the given employees from HR4U MySQL into the MSSQL employee_master.</summary>
    Task<EmployeeSyncResult> DownloadAsync(IReadOnlyCollection<string> employeeCodes, CancellationToken ct);

    /// <summary>Row "Import": copies the employee into the MSSQL employee_master and inserts / updates NFA_USER_MASTER.</summary>
    Task<NFA.Api.DTOs.Hr4uImportResultDto> ImportAsync(NFA.Api.Models.CurrentUser by, string employeeCode, CancellationToken ct, int? onlyOu = null);

    /// <summary>Report "Missing Employees": HR4U records created or modified in a period, with their state in NFA. onlyOu = unit of an MDM user of one unit.</summary>
    Task<NFA.Api.DTOs.Hr4uPeriodReportDto> PeriodReportAsync(DateTime from, DateTime to, string? basis, int? onlyOu, CancellationToken ct);

    /// <summary>Imports several employees; one result each.</summary>
    Task<IReadOnlyList<NFA.Api.DTOs.Hr4uListImportDto>> ImportListAsync(NFA.Api.Models.CurrentUser by, IReadOnlyCollection<string> employeeCodes, int? onlyOu, CancellationToken ct);

    /// <summary>Excel export rows: codes = null → all employees; otherwise the listed employees. MySQL first, MSSQL copy as fallback.</summary>
    Task<NFA.Api.DTOs.Hr4uExportDto> ExportAsync(IReadOnlyCollection<string>? employeeCodes, CancellationToken ct, int? onlyOu = null);
}
