using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>HR4U column names and the error file of the synchronisation.</summary>
public class Hr4uSyncTests
{
    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "NFA";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static Hr4uIssue Issue(string code, string value = "KILN 9") => new(code, "=HYPERLINK(1)", "a@dalmiabharat.com", "Created", "Line", value, "Not found, please complete it");

    [Fact]
    public void Column_names_of_the_requirement_are_the_default()
    {
        var c = new EmployeeMasterColumns().ResolveIn(["emmployee_id", "emp_name", "email_id", "business_unit_name", "line_name", "OU", "department", "designation", "emp_status"]);
        Assert.Equal(("emmployee_id", "email_id", "business_unit_name", "line_name", "OU"), (c.EmployeeCode, c.Email, c.Business, c.Line, c.OperatingUnit));
        Assert.Equal(("department", "designation", "emp_status", ""), (c.Department, c.Designation, c.Status, c.UpdatedOn));
    }

    [Fact]
    public void Other_spellings_are_found_and_unknown_columns_are_left_out()
    {
        var c = new EmployeeMasterColumns { Name = "emp_name", Email = "email_id" }.ResolveIn(["EMPLOYEE_ID", "Employee_Name", "Email", "unit"]);
        Assert.Equal(("EMPLOYEE_ID", "Employee_Name", "Email", "unit", ""), (c.EmployeeCode, c.Name, c.Email, c.OperatingUnit, c.Line));
    }

    [Fact]
    public void Error_file_is_written_once_for_the_same_problems_and_can_be_read()
    {
        var root = Directory.CreateTempSubdirectory("nfa").FullName;
        var clock = new Clock();
        var log = new Hr4uIssueLog(Opt.Of(new AppLoggingOptions()), Opt.Of(new EmployeeMasterOptions { IssueFilesKept = 2 }), new Env(root), clock);
        Assert.Null(log.Write([]));
        var first = log.Write([Issue("1")])!;
        clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(first, log.Write([Issue("1")]));
        clock.Now += TimeSpan.FromHours(1);
        var second = log.Write([Issue("1"), Issue("2", "A, \"B\"")])!;
        Assert.NotEqual(first, second);
        Assert.Equal((second, 2), (log.List()[0].Name, log.List()[0].Issues));
        var text = System.Text.Encoding.UTF8.GetString(log.Read(second));
        Assert.Contains("'=HYPERLINK(1)", text);          // shown as text by Excel
        Assert.Contains("\"A, \"\"B\"\"\"", text);
        clock.Now += TimeSpan.FromHours(1);
        log.Write([Issue("3")]);
        Assert.Equal(2, log.List().Count);                // the oldest file is removed
        Directory.Delete(root, true);
    }

    [Theory]
    [InlineData("../../appsettings.json")]
    [InlineData("HR4U_Sync_Errors_20261223_100000.csv\n")]
    [InlineData("..\\HR4U_Sync_Errors_20261223_100000.csv")]
    public void Only_error_files_can_be_downloaded(string name)
    {
        var log = new Hr4uIssueLog(Opt.Of(new AppLoggingOptions()), Opt.Of(new EmployeeMasterOptions()), new Env(Path.GetTempPath()), new Clock());
        Assert.Throws<NotFoundException>(() => log.Read(name));
    }
}
