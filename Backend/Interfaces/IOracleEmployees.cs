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

    /// <summary>Address and request as text, without user name and password. Address is empty when the service is not configured.</summary>
    (string Address, string Request) Describe() => (string.Empty, string.Empty);

    /// <summary>Sends the request and returns the HTTP answer: status and headers, the body, and the employees when the call succeeded.</summary>
    Task<(bool Ok, string Response, IReadOnlyList<OracleEmployeeDto> Employees)> TestAsync(CancellationToken ct) => throw new NotSupportedException();
}
