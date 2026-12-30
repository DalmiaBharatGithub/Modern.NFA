using System.Net;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NFA.Api.Models;
using NFA.Api.Services;
using NFA.Api.Services.Scheduler;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Sources, destinations and error files on the Scheduler screen.</summary>
public class JobEndpointTests
{
    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "NFA";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class Server(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "text/xml") });
    }
    private static readonly OracleReportOptions Settings = new() { Url = "https://hr.example/report", UserName = "svc-user", Password = "S3cret-Pw", ReportPath = "/Custom/X.xdm" };
    private static OracleEmployeeService Oracle(HttpStatusCode code, string body) => new(new HttpClient(new Server(code, body)), Opt.Of(Settings), NullLogger<OracleEmployeeService>.Instance);

    [Fact]
    public void The_api_request_is_shown_without_user_and_password()
    {
        var (address, request) = Oracle(HttpStatusCode.OK, "").Describe();
        Assert.Equal(Settings.Url, address);
        Assert.Contains("/Custom/X.xdm", request);
        Assert.DoesNotContain(Settings.Password, request);
        Assert.DoesNotContain(Settings.UserName, request);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Settings.UserName}:{Settings.Password}")), request);
    }

    [Fact]
    public async Task The_api_answer_shows_rows_but_not_the_raw_report()
    {
        var report = Convert.ToBase64String(Encoding.UTF8.GetBytes("<DATA_DS><G_1><EMP_NAME>A RAO</EMP_NAME><EMPCODE>7</EMPCODE><DOB>1980-01-01</DOB></G_1></DATA_DS>"));
        var (ok, response, employees) = await Oracle(HttpStatusCode.OK, $"<r xmlns:n=\"u\"><n:reportBytes>{report}</n:reportBytes></r>").TestAsync(default);
        Assert.True(ok);
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.DoesNotContain(report, response);
        Assert.Equal("A RAO", Assert.Single(employees).EmpName);
    }

    [Fact]
    public async Task An_error_page_of_the_api_does_not_show_the_password()
    {
        var (ok, response, _) = await Oracle(HttpStatusCode.InternalServerError, "login svc-user / S3cret-Pw failed").TestAsync(default);
        Assert.False(ok);
        Assert.Contains("500", response);
        Assert.Contains("login *** / *** failed", response);
    }

    [Fact]
    public void Error_files_are_found_in_the_result_text()
    {
        Assert.Equal(["HR4U_Sync_Errors_20261224_090000.csv", "Job_Errors_EMPLOYEE_SYNC_20261224_090001.csv"],
            JobErrorFiles.NamesIn("4 problem(s) in HR4U_Sync_Errors_20261224_090000.csv.\nError file: Job_Errors_EMPLOYEE_SYNC_20261224_090001.csv"));
        Assert.Empty(JobErrorFiles.NamesIn("no file"));
        Assert.Empty(JobErrorFiles.NamesIn(null));
    }

    [Fact]
    public void Error_file_is_written_read_and_protected()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var env = new Env(root);
            var hr4u = new Hr4uIssueLog(Opt.Of(new AppLoggingOptions()), Opt.Of(new EmployeeMasterOptions()), env, TimeProvider.System);
            var files = new JobErrorFiles(Opt.Of(new AppLoggingOptions()), env, hr4u, TimeProvider.System);
            Assert.Null(files.Write("MAIL_DISPATCH", []));
            var name = files.Write("MAIL_DISPATCH", [new JobProblem("MAIL_DISPATCH", "Send mails", "NFA/1", "=bad, address")])!;
            Assert.True(files.Exists(name));
            Assert.Contains("NFA/1,\"'=bad, address\"", Encoding.UTF8.GetString(files.Read(name)));
            Assert.Equal(name, files.Write("MAIL_DISPATCH", [new JobProblem("MAIL_DISPATCH", "Send mails", "NFA/1", "=bad, address")]));
            foreach (var bad in new[] { "../appsettings.json", "..\\" + name, name + "\n", "Job_Errors_X.csv" })
            {
                Assert.False(files.Exists(bad));
                Assert.Throws<NotFoundException>(() => files.Read(bad));
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Problems_of_a_run_name_their_step()
    {
        var run = new JobRun(1, "Mail", "X", [("MAIL_DISPATCH", SchedulerTasks.ReadMails), ("MAIL_DISPATCH", SchedulerTasks.SendMails)]);
        JobProgress.Attach(run);
        run.BeginTask("MAIL_DISPATCH");
        JobProgress.Step(SchedulerTasks.SendMails);
        JobProgress.Problem("NFA/1", "no address");
        JobProgress.Attach(null);
        Assert.Equal(new JobProblem("MAIL_DISPATCH", SchedulerTasks.SendMails, "NFA/1", "no address"), Assert.Single(run.Problems));
        run.Complete(false, "Error file: Job_Errors_MAIL_DISPATCH_20261224_090001.csv");
        Assert.Single(run.View().ErrorFiles!);
    }
}
