using NFA.Api.DTOs;

namespace NFA.Api.Interfaces;

/// <summary>Employee master data from the Oracle HCM (BI Publisher) report NFA_TOOL_DM.</summary>
public interface IOracleEmployeeService
{
    /// <summary>All employees; with <paramref name="leaversOnly"/> only those that have a last working day.</summary>
    Task<IReadOnlyList<OracleEmployeeDto>> GetEmployeesAsync(bool leaversOnly, CancellationToken ct);

    /// <summary>The DATA_DS XML of the report, as returned by Oracle.</summary>
    Task<string> GetDataXmlAsync(CancellationToken ct);

    /// <summary>The base64 report exactly as returned by Oracle.</summary>
    Task<string> GetReportBase64Async(CancellationToken ct);
}
