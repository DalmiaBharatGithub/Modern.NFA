using System.Globalization;
using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>Calls the Oracle BI Publisher ReportService (SOAP runDataModel) and turns the report into employee rows.</summary>
public sealed class OracleEmployeeService(HttpClient http, IOptions<OracleReportOptions> options, ILogger<OracleEmployeeService> logger) : IOracleEmployeeService
{
    private readonly OracleReportOptions _opt = options.Value;

    public Task<string> GetReportBase64Async(CancellationToken ct) => FetchReportBase64Async(ct);

    public async Task<string> GetDataXmlAsync(CancellationToken ct) =>
        OracleReportParser.ExtractDataXml(OracleReportParser.DecodeReport(await FetchReportBase64Async(ct)));

    public async Task<IReadOnlyList<OracleEmployeeDto>> GetEmployeesAsync(bool leaversOnly, CancellationToken ct)
    {
        var employees = OracleReportParser.ParseEmployees(OracleReportParser.DecodeReport(await FetchReportBase64Async(ct)));
        return leaversOnly ? employees.Where(e => e.Lwd.Length > 0).ToList() : employees;
    }

    private async Task<string> FetchReportBase64Async(CancellationToken ct)
    {
        if (!Configured)
        {
            logger.LogError("OracleReport settings (Url, UserName, Password, ReportPath) are not configured.");
            throw new ServiceUnavailableException("The employee data source is not configured. Please contact the administrator.");
        }

        using var request = NewRequest();

        string body;
        try
        {
            using var response = await http.SendAsync(request, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Oracle report service returned HTTP {Status}.", (int)response.StatusCode);
                throw new ServiceUnavailableException("The employee data source returned an error. Please try again later.");
            }
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Oracle report service could not be reached.");
            throw new ServiceUnavailableException("The employee data source could not be reached. Please try again later.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Oracle report service timed out after {Seconds}s.", _opt.TimeoutSeconds);
            throw new ServiceUnavailableException("The employee data source took too long to respond. Please try again later.");
        }

        return OracleReportParser.ExtractReportBytes(body);
    }

    private bool Configured => !(string.IsNullOrWhiteSpace(_opt.Url) || string.IsNullOrWhiteSpace(_opt.UserName) || string.IsNullOrWhiteSpace(_opt.Password) || string.IsNullOrWhiteSpace(_opt.ReportPath));

    private HttpRequestMessage NewRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _opt.Url) { Content = new StringContent(BuildEnvelope(_opt.UserName, _opt.Password, _opt.ReportPath), Encoding.UTF8, "text/plain") };
        request.Headers.TryAddWithoutValidation("SOAPAction", "runDataModel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_opt.UserName}:{_opt.Password}")));
        return request;
    }

    public (string Address, string Request) Describe() => !Configured ? (string.Empty, string.Empty)
        : (_opt.Url, $"POST {_opt.Url}\nContent-Type: text/plain; charset=utf-8\nSOAPAction: runDataModel\nAuthorization: Basic ***\n\n{BuildEnvelope("***", "***", _opt.ReportPath)}");

    public async Task<(bool Ok, string Response, IReadOnlyList<OracleEmployeeDto> Employees)> TestAsync(CancellationToken ct)
    {
        const int shown = 1500;
        using var request = NewRequest();
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        // An error page can repeat what was sent.
        var visible = body.Length > shown ? $"{body[..shown]}\n… ({body.Length:N0} characters in total)" : body;
        foreach (var secret in new[] { _opt.Password, _opt.UserName, request.Headers.Authorization!.Parameter! }) visible = visible.Replace(secret, "***");
        var head = $"HTTP/{response.Version} {(int)response.StatusCode} {response.ReasonPhrase}\nContent-Type: {response.Content.Headers.ContentType}\n\n";
        if (!response.IsSuccessStatusCode) return (false, head + visible, []);
        // The report itself is shown as rows; its base64 text would contain all personal data.
        visible = System.Text.RegularExpressions.Regex.Replace(body, "(<(?:[A-Za-z0-9]+:)?reportBytes[^>]*>)([^<]*)", m => $"{m.Groups[1].Value}… base64, {m.Groups[2].Length:N0} characters …");
        if (visible.Length > shown) visible = visible[..shown] + "\n…";
        try { return (true, head + visible, OracleReportParser.ParseEmployees(OracleReportParser.DecodeReport(OracleReportParser.ExtractReportBytes(body)))); }
        catch (ServiceUnavailableException ex) { return (false, $"{head}{visible}\n\n{ex.Message}", []); }
    }

    private static string BuildEnvelope(string user, string password, string reportPath) => $"""
        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:v2="http://xmlns.oracle.com/oxp/service/v2">
          <soapenv:Header/>
          <soapenv:Body>
            <v2:runDataModel>
              <v2:reportRequest>
                <v2:parameterNameValues/>
                <v2:reportAbsolutePath>{SecurityElement.Escape(reportPath)}</v2:reportAbsolutePath>
                <v2:sizeOfDataChunkDownload>-1</v2:sizeOfDataChunkDownload>
              </v2:reportRequest>
              <v2:userID>{SecurityElement.Escape(user)}</v2:userID>
              <v2:password>{SecurityElement.Escape(password)}</v2:password>
            </v2:runDataModel>
          </soapenv:Body>
        </soapenv:Envelope>
        """;
}

/// <summary>Pure parsing of the Oracle SOAP response / report XML (no I/O, unit tested).</summary>
public static class OracleReportParser
{
    private static readonly string[] RowMarkers = ["EMP_NAME", "EMPCODE", "PERSON_NUMBER", "PERSON_ID"];

    /// <summary>Returns the base64 text of &lt;reportBytes&gt; (empty when the report has no data).</summary>
    public static string ExtractReportBytes(string soapXml)
    {
        var doc = Load(soapXml);
        var node = doc?.Descendants().FirstOrDefault(e => e.Name.LocalName == "reportBytes")
            ?? throw new ServiceUnavailableException("The employee data source returned an unexpected response.");
        return node.Value.Trim();
    }

    public static string DecodeReport(string base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return string.Empty;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(base64)).TrimStart('\uFEFF');
        }
        catch (FormatException)
        {
            throw new ServiceUnavailableException("The employee data source returned an unexpected response.");
        }
    }

    /// <summary>Inner XML of the DATA_DS element.</summary>
    public static string ExtractDataXml(string reportXml)
    {
        var ds = Load(reportXml)?.Descendants().FirstOrDefault(e => e.Name.LocalName == "DATA_DS");
        return ds is null ? string.Empty : string.Concat(ds.Nodes());
    }

    public static IReadOnlyList<OracleEmployeeDto> ParseEmployees(string reportXml)
    {
        var doc = Load(reportXml);
        if (doc is null) return [];

        // A row is the element that directly holds the employee fields (G_1 in the current data model).
        var rows = doc.Descendants().Where(e => e.Elements().Any(c => Array.IndexOf(RowMarkers, c.Name.LocalName) >= 0));
        var list = new List<OracleEmployeeDto>();
        foreach (var row in rows)
        {
            var f = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in row.Elements()) f.TryAdd(c.Name.LocalName, c.Value.Trim());
            string V(string name) => f.GetValueOrDefault(name, string.Empty);

            list.Add(new OracleEmployeeDto(
                V("EMP_NAME"), FormatDate(V("DOJ")), V("LEGALEMPLOYER"), V("DEPARTMENT"), V("GRADE"), V("JOB"),
                V("WORK_LOCATION"), V("BASE_LOCATION"), V("WORK_EMAIL"), V("MOBILE"), V("PERSON_NUMBER"), V("GRADE_CODE"),
                V("EMPCODE"), V("BUSINESS_UNIT_NAME"), V("PERSON_ID"), FormatDate(V("PH_LAST_UPDATE_DATE")), V("REGION"), V("OU"),
                V("STATUS"), V("DOB"), FormatDate(V("LWD")), V("DEPTFUNCTIONGROUPING"), V("DEPTFUNCTION"), V("GROUP_DOJ"),
                V("MGR_EMAIL"), V("MANAGER_EMP_CODE"), V("MANAGER_NAME"), V("REHIRE"), V("LINE"), V("LAST_UPDATE_DATE")));
        }
        return list;
    }

    private static string FormatDate(string raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)
            : string.Empty;

    private static XDocument? Load(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            throw new ServiceUnavailableException("The employee data source returned an unexpected response.");
        }
    }
}
