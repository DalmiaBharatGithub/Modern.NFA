using System.Text;
using NFA.Api.Models;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

public class OracleReportParserTests
{
    private const string Report = """
        <?xml version="1.0" encoding="UTF-8"?>
        <DATA_DS>
        <G_1>
        <EMP_NAME>A &amp; B</EMP_NAME><DOJ>2020-01-05T00:00:00.000+05:30</DOJ><EMPCODE>E1</EMPCODE><LWD>2024-03-31T00:00:00.000+05:30</LWD><REHIRE>N</REHIRE><GROUP_DOJ>2019-01-01</GROUP_DOJ>
        </G_1>
        <G_1>
        <EMP_NAME>C</EMP_NAME><DOJ>not a date</DOJ><EMPCODE>E2</EMPCODE>
        </G_1>
        </DATA_DS>
        """;

    private static string Soap(string payload) =>
        $"<env:Envelope xmlns:env=\"http://schemas.xmlsoap.org/soap/envelope/\"><env:Body><ns2:runDataModelResponse xmlns:ns2=\"http://xmlns.oracle.com/oxp/service/v2\"><ns2:runDataModelReturn><ns2:reportBytes>{payload}</ns2:reportBytes></ns2:runDataModelReturn></ns2:runDataModelResponse></env:Body></env:Envelope>";

    [Fact]
    public void Parses_rows_formats_dates_and_reads_rehire_from_its_own_tag()
    {
        var rows = OracleReportParser.ParseEmployees(Report);
        Assert.Equal(2, rows.Count);
        Assert.Equal("A & B", rows[0].EmpName);
        Assert.Equal("05-Jan-2020", rows[0].Doj);
        Assert.Equal("31-Mar-2024", rows[0].Lwd);
        Assert.Equal("N", rows[0].Rehire);
        Assert.Equal("2019-01-01", rows[0].GroupDoj);
        Assert.Equal("", rows[1].Doj);
        Assert.Equal("", rows[1].Lwd);
    }

    [Fact]
    public void Decodes_report_bytes_from_a_namespaced_soap_response()
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Report));
        var decoded = OracleReportParser.DecodeReport(OracleReportParser.ExtractReportBytes(Soap(b64)));
        Assert.Equal(2, OracleReportParser.ParseEmployees(decoded).Count);
        Assert.Contains("<EMPCODE>E2</EMPCODE>", OracleReportParser.ExtractDataXml(decoded));
    }

    [Fact]
    public void Empty_report_gives_no_rows_and_a_fault_is_reported_as_unavailable()
    {
        Assert.Empty(OracleReportParser.ParseEmployees(OracleReportParser.DecodeReport(OracleReportParser.ExtractReportBytes(Soap("")))));
        Assert.Throws<ServiceUnavailableException>(() => OracleReportParser.ExtractReportBytes("<env:Envelope xmlns:env=\"x\"><env:Body><env:Fault/></env:Body></env:Envelope>"));
        Assert.Throws<ServiceUnavailableException>(() => OracleReportParser.ExtractReportBytes("not xml"));
    }
}
