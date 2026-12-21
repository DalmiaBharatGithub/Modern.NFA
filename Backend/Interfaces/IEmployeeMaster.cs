namespace NFA.Api.Interfaces;

/// <summary>
/// One HR4U employee: a row of MySQL nintex_workflow.employee_master or of its MSSQL copy (same structure).
/// Values = every column of the row by column name (raw values), used to copy the full row into MSSQL.
/// </summary>
public sealed record EmployeeMasterRecord(
    string EmployeeCode, long? EmployeeNumber, string Name, string Email, string? Login,
    string? Business, string? OperatingUnit, string? Department, string? Designation,
    DateTime? SourceUpdatedOn, IReadOnlyDictionary<string, object?> Values)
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

public sealed record EmployeeSyncResult(int Pulled, int Inserted, int Updated, TimeSpan Duration);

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

    /// <summary>"Download Search Results": copies the given employees from HR4U MySQL into the MSSQL employee_master.</summary>
    Task<EmployeeSyncResult> DownloadAsync(IReadOnlyCollection<string> employeeCodes, CancellationToken ct);

    /// <summary>Row "Import": copies the employee into the MSSQL employee_master and inserts / updates NFA_USER_MASTER.</summary>
    Task<NFA.Api.DTOs.Hr4uImportResultDto> ImportAsync(NFA.Api.Models.CurrentUser by, string employeeCode, CancellationToken ct);

    /// <summary>Excel export rows: codes = null → all employees; otherwise the listed employees. MySQL first, MSSQL copy as fallback.</summary>
    Task<NFA.Api.DTOs.Hr4uExportDto> ExportAsync(IReadOnlyCollection<string>? employeeCodes, CancellationToken ct);
}
