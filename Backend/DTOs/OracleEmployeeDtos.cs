using System.Text.Json.Serialization;

namespace NFA.Api.DTOs;

/// <summary>Output format of <c>GET api/hr/employees</c> (legacy servData "parameter").</summary>
public enum EmployeeFormat
{
    /// <summary>All employees as JSON.</summary>
    Json,
    /// <summary>Only employees that have a last working day, as JSON (feed for SAP).</summary>
    Jsap,
    /// <summary>The raw DATA_DS XML of the Oracle report.</summary>
    Text,
    /// <summary>The raw base64 report returned by Oracle.</summary>
    B64,
}

/// <summary>One employee row of the Oracle HCM report. Property names are the legacy column names so existing consumers keep working.</summary>
public sealed record OracleEmployeeDto(
    [property: JsonPropertyName("EMP_NAME")] string EmpName,
    [property: JsonPropertyName("DOJ")] string Doj,
    [property: JsonPropertyName("LEGALEMPLOYER")] string LegalEmployer,
    [property: JsonPropertyName("DEPARTMENT")] string Department,
    [property: JsonPropertyName("GRADE")] string Grade,
    [property: JsonPropertyName("JOB")] string Job,
    [property: JsonPropertyName("WORK_LOCATION")] string WorkLocation,
    [property: JsonPropertyName("BASE_LOCATION")] string BaseLocation,
    [property: JsonPropertyName("WORK_EMAIL")] string WorkEmail,
    [property: JsonPropertyName("MOBILE")] string Mobile,
    [property: JsonPropertyName("PERSON_NUMBER")] string PersonNumber,
    [property: JsonPropertyName("GRADE_CODE")] string GradeCode,
    [property: JsonPropertyName("EMPCODE")] string EmpCode,
    [property: JsonPropertyName("BUSINESS_UNIT_NAME")] string BusinessUnitName,
    [property: JsonPropertyName("PERSON_ID")] string PersonId,
    [property: JsonPropertyName("PH_LAST_UPDATE_DATE")] string PhLastUpdateDate,
    [property: JsonPropertyName("REGION")] string Region,
    [property: JsonPropertyName("OU")] string Ou,
    [property: JsonPropertyName("STATUS")] string Status,
    [property: JsonPropertyName("DOB")] string Dob,
    [property: JsonPropertyName("LWD")] string Lwd,
    [property: JsonPropertyName("DEPTFUNCTIONGROUPING")] string DeptFunctionGrouping,
    [property: JsonPropertyName("DEPTFUNCTION")] string DeptFunction,
    [property: JsonPropertyName("GROUP_DOJ")] string GroupDoj,
    [property: JsonPropertyName("MGR_EMAIL")] string MgrEmail,
    [property: JsonPropertyName("MANAGER_EMP_CODE")] string ManagerEmpCode,
    [property: JsonPropertyName("MANAGER_NAME")] string ManagerName,
    [property: JsonPropertyName("REHIRE")] string Rehire,
    [property: JsonPropertyName("LINE")] string Line,
    [property: JsonPropertyName("LAST_UPDATE_DATE")] string LastUpdateDate);
