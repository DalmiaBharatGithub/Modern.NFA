using Microsoft.AspNetCore.Mvc;
using NFA.Api.Authentication;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>Employee master data from Oracle HCM (replaces the legacy servData web method).</summary>
[Route("api/hr")]
[FormPermission(Forms.Users)] // personal data of all employees
[AllUnitsOnly]
public sealed class OracleEmployeesController(IOracleEmployeeService employees) : BaseApiController
{
    /// <summary>
    /// Employees from the Oracle report NFA_TOOL_DM. <c>format</c>: <c>json</c> (default) = all employees, <c>jsap</c> = only employees with a last working day,
    /// <c>text</c> = raw DATA_DS XML (text/plain), <c>b64</c> = raw base64 report (text/plain).
    /// </summary>
    [HttpGet("employees")]
    [Produces("application/json", "text/plain")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OracleEmployeeDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Employees([FromQuery] EmployeeFormat format, CancellationToken ct) => format switch
    {
        EmployeeFormat.Text => Content(await employees.GetDataXmlAsync(ct), "text/plain"),
        EmployeeFormat.B64 => Content(await employees.GetReportBase64Async(ct), "text/plain"),
        _ => Envelope(await employees.GetEmployeesAsync(format == EmployeeFormat.Jsap, ct)),
    };
}
