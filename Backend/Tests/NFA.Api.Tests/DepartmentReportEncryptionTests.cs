using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Release of 25 December 2026: department masters, employee status, ADMIN / Super User, Excel report and encrypted settings.</summary>
public class DepartmentReportEncryptionTests
{
    [Fact]
    public void Department_and_function_group_masters()
    {
        var d = MasterTableDef.All["functions"];
        Assert.Equal(["NF_GROUP", "NF_DESC", "NF_FUNCTION_HRNM", "NF_ACTIVE"], d.Columns.Select(c => c.Name));
        Assert.Equal(0, d.InactiveValue);
        Assert.Equal("COMMON_FUNCTION_GROUP", MasterTableDef.All["function-group"].Table);
        Assert.False(MasterTableDef.All.ContainsKey("pr-group"));
        Assert.NotNull(MenuCatalog.Find("master-function-group"));
    }

    private static readonly DateTime Today = new(2026, 12, 25);
    private static EmployeeMasterRecord Emp(string? status, DateTime? last = null) => new("1", 1, "A", "a@dalmiacement.com", null, null, null, null, null, null,
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["status"] = status, ["last_working_date"] = last });

    [Theory]
    [InlineData("Active", true)]
    [InlineData("Serving", true)]              // unknown word: not lost any more
    [InlineData("On Notice Period", true)]
    [InlineData("Inactive", false)]
    [InlineData("Separated", false)]
    [InlineData("Left", false)]
    [InlineData("Resigned", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Employment_status(string? status, bool active) => Assert.Equal(active, EmployeeEligibility.IsEligible(Emp(status), new EmployeeMasterOptions(), Today));

    [Fact]
    public void Resigned_employee_is_active_until_the_last_working_date()
    {
        Assert.True(EmployeeEligibility.IsEligible(Emp("Resigned", Today), new EmployeeMasterOptions(), Today));
        Assert.False(EmployeeEligibility.IsEligible(Emp("Resigned", Today.AddDays(-1)), new EmployeeMasterOptions(), Today));
        Assert.True(EmployeeEligibility.IsUnknownStatus(Emp("Serving"), new EmployeeMasterOptions()));
    }

    [Fact]
    public void Admin_sees_all_units_also_when_rule_6_is_inactive()
    {
        LogUserContextDto Ctx(int type, int universal) => new(type, 0, universal, 11, 1, "") { RulesOff = new HashSet<string> { RuleCodes.AllUnits } };
        Assert.True(OuAccess.SeesAllUnits(Ctx(4, 0), 4, AccessArea.Report));
        Assert.False(OuAccess.SeesAllUnits(Ctx(2, 1), 4, AccessArea.Report));
    }

    [Fact]
    public void Workbook_is_valid_xml_and_keeps_formulas_as_text()
    {
        var rows = new List<Hr4uDiscrepancyService.Row>
        {
            new(Today, "1", "A & <B>", "a@x", 11, "RGP", "Rajgangpur", "Civil", "Created", "Department", "=1+1", "Not found\u0001"),
            new(Today, "2", "C", "c@x", 0, "", "", "", "Not saved", "User", "", "Name missing"),
        };
        using var zip = new ZipArchive(new MemoryStream(Hr4uDiscrepancyService.Workbook(rows, "All operating units", Today)));
        foreach (var e in zip.Entries) { using var s = e.Open(); XDocument.Load(s); }
        using var sheet = zip.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var text = new StreamReader(sheet).ReadToEnd();
        Assert.Contains(">=1+1</t>", text);
        Assert.DoesNotContain("<f>", text);
        Assert.Contains("autoFilter", text);
        Assert.Equal(8, zip.Entries.Count);
    }

    [Theory]
    [InlineData("ConnectionStrings__NfaDb", true)]
    [InlineData("Jwt:SigningKey", true)]
    [InlineData("Auth__MasterPassword__Prefix", true)]
    [InlineData("Auth__MasterPassword__Enabled", false)]
    [InlineData("ASPNETCORE_ENVIRONMENT", false)]
    [InlineData("Ldap:Server", false)]
    public void Which_settings_are_secret(string key, bool secret) => Assert.Equal(secret, SettingsEncryption.IsSecret(key));

    [Fact]
    public void Encrypted_settings_are_read_back()
    {
        // DPAPI exists on Windows only; the bytes are turned around instead.
        SettingsEncryption.Protector = SettingsEncryption.Unprotector = b => b.Reverse().ToArray();
        const string xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <!-- note -->\r\n  <aspNetCore><environmentVariables>\r\n    <environmentVariable name=\"ASPNETCORE_ENVIRONMENT\" value=\"Quality\" />\r\n" +
            "    <environmentVariable name=\"ConnectionStrings__NfaDb\"\r\n                         value=\"Server=x;Password=a&amp;b;\" />\r\n    <environmentVariable name=\"Jwt__SigningKey\" value=\"\" />\r\n  </environmentVariables></aspNetCore>\r\n</configuration>";
        var (file, done, already) = SettingsEncryption.EncryptWebConfig(Encoding.UTF8.GetBytes(xml));
        var text = Encoding.UTF8.GetString(file);
        Assert.Equal(["ConnectionStrings__NfaDb"], done);
        Assert.Equal(0, already);
        Assert.DoesNotContain("Password=a", text);
        Assert.Contains("<!-- note -->\r\n", text);
        Assert.Contains("value=\"Quality\"", text);
        var again = SettingsEncryption.EncryptWebConfig(file);
        Assert.Empty(again.Done);
        Assert.Equal(1, again.Already);

        var value = XDocument.Parse(text).Descendants("environmentVariable").Single(e => e.Attribute("name")!.Value == "ConnectionStrings__NfaDb").Attribute("value")!.Value;
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NfaDb"] = value, ["Other"] = "plain" });
        SettingsEncryption.AddDecrypted(config, Path.GetTempPath());
        Assert.Equal("Server=x;Password=a&b;", config.GetConnectionString("NfaDb"));

        var json = SettingsEncryption.EncryptJson(Encoding.UTF8.GetBytes("{\n  // comment\n  \"Auth\": { \"MasterPassword\": { \"Enabled\": true, \"Prefix\": \"geheim\" } },\n  \"Mail\": { \"Host\": \"h\" },\n}"));
        Assert.Equal(["Auth:MasterPassword:Prefix"], json.Done);
        Assert.Contains("// comment", Encoding.UTF8.GetString(json.Content));
        Assert.DoesNotContain("geheim", Encoding.UTF8.GetString(json.Content));
    }

    [Fact]
    public void Slips_in_web_config_are_repaired_and_appSettings_are_moved()
    {
        SettingsEncryption.Protector = SettingsEncryption.Unprotector = b => b.Reverse().ToArray();
        const string xml = "<configuration><location><system.webServer><aspNetCore><environmentVariables>" +
            "<environmentVariable name=\"ConnectionStrings__NintexDb\" value=\"value=&quot;Server=h;Password=x1;\" /><environmentVariable name=\"OracleReport__Password\" value=\"&quot;&quot;\" />" +
            "<environmentVariable name=\"Jwt__SigningKey\" value=\"used\" /></environmentVariables></aspNetCore></system.webServer></location>" +
            "<appSettings><add key=\"Jwt__SigningKey\" value=\"old\" /><add key=\"Auth__MasterPassword__Prefix\" value=\"onlyhere\" /><add key=\"AzureAd__TenantId\" /><add key=\"Other\" value=\"stays\" /></appSettings></configuration>";
        var notes = new List<string>();
        var (file, done, _) = SettingsEncryption.EncryptWebConfig(Encoding.UTF8.GetBytes(xml), notes);
        var result = XDocument.Load(new MemoryStream(file));
        string Read(string name) => result.Descendants("environmentVariable").Single(e => e.Attribute("name")!.Value == name).Attribute("value")!.Value;
        Assert.Equal("Server=h;Password=x1;", SettingsEncryption.Decrypt(Read("ConnectionStrings__NintexDb")));
        Assert.Equal("used", SettingsEncryption.Decrypt(Read("Jwt__SigningKey")));
        Assert.Equal("onlyhere", SettingsEncryption.Decrypt(Read("Auth__MasterPassword__Prefix")));
        Assert.Equal(string.Empty, Read("OracleReport__Password"));
        Assert.Equal("Other", Assert.Single(result.Descendants("add")).Attribute("key")!.Value);
        Assert.Equal(3, done.Count);
        foreach (var secret in new[] { "x1", "onlyhere", "old" }) { Assert.DoesNotContain(secret, Encoding.UTF8.GetString(file)); Assert.DoesNotContain(notes, n => n.Contains(secret)); }
    }

    [Fact]
    public void A_wrong_value_that_is_encrypted_already_is_repaired()
    {
        SettingsEncryption.Protector = SettingsEncryption.Unprotector = b => b.Reverse().ToArray();
        var bad = SettingsEncryption.Encrypt("value=\"Server=h;Password=x1;");
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NintexDb"] = bad });
        SettingsEncryption.AddDecrypted(config, Path.GetTempPath());
        Assert.Equal("Server=h;Password=x1;", config.GetConnectionString("NintexDb"));
        Assert.DoesNotContain("x1", Assert.Single(SettingsEncryption.Repaired));
        var (file, done, already) = SettingsEncryption.EncryptWebConfig(Encoding.UTF8.GetBytes($"<c><environmentVariables><environmentVariable name=\"ConnectionStrings__NintexDb\" value=\"{bad}\" /></environmentVariables></c>"));
        Assert.Equal((1, 0), (done.Count, already));
        Assert.Equal("Server=h;Password=x1;", SettingsEncryption.Decrypt(XDocument.Load(new MemoryStream(file)).Descendants("environmentVariable").Single().Attribute("value")!.Value));
    }

    [Theory]
    [InlineData("ConnectionStrings:A", "Server=h;Password=\"a;b\"", "Server=h;Password=\"a;b\"")]
    [InlineData("ConnectionStrings:A", "\"Server=h;Password=x\"", "Server=h;Password=x")]
    [InlineData("ConnectionStrings:A", "value=\"Server=h;Password=\"a;b\"", "Server=h;Password=\"a;b\"")]
    [InlineData("Jwt:SigningKey", "\"abc\"", "\"abc\"")]      // a password may contain quotation marks
    public void Only_clear_slips_are_changed(string key, string value, string expected) => Assert.Equal(expected, SettingsEncryption.Clean(key, value));

    private static readonly Dictionary<string, string> Texts = new() { ["NUM_USER_NAME"] = new string('A', 60), ["NUM_USER_MAIL"] = "a@dalmiacement.com", ["NUM_USER_WITHOUT_DOMAIN"] = "a.b" };

    [Theory]
    [InlineData(2627, "Violation of UNIQUE KEY constraint 'UQ_X'. Cannot insert duplicate key in object 'dbo.NFA_USER_MASTER'. The duplicate key value is (a@dalmiacement.com).", "E-mail", "a@dalmiacement.com", "must be unique")]
    [InlineData(8152, "String or binary data would be truncated.", "Name", "AAAA", "60 characters, NFA allows 50")]
    [InlineData(515, "Cannot insert the value NULL into column 'NUM_DESIGNATION', table 'NFA.dbo.NFA_USER_MASTER'; column does not allow nulls.", "Designation", "", "is missing")]
    [InlineData(8115, "Arithmetic overflow error converting expression to data type int.", "Database", "", "too large")]
    [InlineData(99999, "Something new.", "Database", "", "Something new.")]
    public void Database_errors_name_the_field_and_the_reason(int number, string message, string field, string value, string reason)
    {
        var r = SaveError.Explain(number, message, Texts, new Dictionary<string, int> { ["NUM_USER_NAME"] = 50, ["NUM_USER_MAIL"] = 100 });
        Assert.Equal(field, r.Field);
        Assert.StartsWith(value, r.Value);
        Assert.Contains(reason, r.Problem);
        Assert.Contains(message, r.Problem);
    }

    [Fact]
    public void Failure_mail_goes_to_the_test_address_in_qa_and_encodes_the_reason()
    {
        var o = new NotificationOptions { RecipientOverride = new() { Mode = "Dummy", To = ["test@x.com"] } };
        using var m = NFA.Api.Services.Scheduler.JobFailureMail.Message(o, "HR4U Employee Sync", "Schedule", "Quality", "", [new("EMPLOYEE_SYNC", "Read", "", "<b>not valid</b>")], Today, 3);
        MailDispatcher.Address(m, o, ["admin@x.com"]);
        Assert.Equal("test@x.com", Assert.Single(m.To).Address);
        Assert.Contains("&lt;b&gt;not valid", m.Body);
        Assert.Contains("3 more failure(s)", m.Body);
    }

    [Fact]
    public void Report_rules_and_sync_user_menu()
    {
        Assert.DoesNotContain(Forms.Rules, RuleCodes.Selectable(RuleCodes.UnitMdm)!);
        Assert.Contains(Forms.Users, RuleCodes.Selectable(RuleCodes.UnitMdm)!);
        Assert.Null(RuleCodes.Selectable(RuleCodes.UniversalMdm));
        foreach (var f in new[] { Forms.MissingEmployees, Forms.DiscrepancyReport, Forms.SyncErrors }) Assert.Equal(Forms.Users, MenuCatalog.ParentOf(f));
        Assert.Equal(Forms.Users, MenuCatalog.ParentOf(Forms.SyncUser));
        Assert.True(MenuCatalog.IsProtected(Forms.SyncUser));
    }

    [Fact]
    public void A_value_of_another_server_stops_the_start_with_the_name_of_the_setting()
    {
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = SettingsEncryption.Mark + "not base64" });
        var ex = Assert.Throws<InvalidOperationException>(() => SettingsEncryption.AddDecrypted(config, Path.GetTempPath()));
        Assert.Contains("Jwt:SigningKey", ex.Message);
    }

    private static AccessFacts Mdm(bool oneUnit, string? denied = null) => new()
    {
        UserActive = true, OneUnitOnly = oneUnit,
        RuleGrants = RuleCodes.DefaultItems[oneUnit ? RuleCodes.UnitMdm : RuleCodes.UniversalMdm].ToDictionary(f => f, _ => "MDM"),
        Individual = denied is null ? new Dictionary<(string, string), int>() : new Dictionary<(string, string), int> { [(denied, PermissionRules.AccessType)] = PermissionRules.No },
    };

    [Fact]
    public void Mdm_rules_open_masters_and_administration()
    {
        foreach (var f in new[] { Forms.MasterTable("lines"), Forms.Users, Forms.DiscrepancyReport, Forms.MissingEmployees, Forms.SyncErrors, Forms.Routing })
        {
            Assert.True(PermissionRules.CanAccess(Mdm(true), f), f);
            Assert.True(PermissionRules.CanAccess(Mdm(false), f), f);
        }
        // Rules and Scheduler apply to all units; the Scheduler would otherwise follow User Maintenance.
        foreach (var f in new[] { Forms.Rules, Forms.Scheduler }) { Assert.False(PermissionRules.CanAccess(Mdm(true), f), f); Assert.True(PermissionRules.CanAccess(Mdm(false), f), f); }
        Assert.False(PermissionRules.CanAccess(Mdm(false, Forms.Users), Forms.Users));
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true }, Forms.Users));
    }

    [Fact]
    public void Period_statement_uses_only_the_dates_that_exist()
    {
        Assert.Equal("SELECT * FROM `employee_master` WHERE (`updated_on` >= @From AND `updated_on` < @To) ORDER BY `updated_on` DESC LIMIT @Max", EmployeeMasterSource.PeriodSql("employee_master", "updated_on"));
        Assert.Contains(" OR (`updated_on` >= @From", EmployeeMasterSource.PeriodSql("employee_master", "created_on", "updated_on"));
        Assert.Equal("created_at", new EmployeeMasterColumns().ResolveIn(["emp_code", "created_at"]).CreatedOn);
        Assert.Equal(string.Empty, new EmployeeMasterColumns().ResolveIn(["emp_code"]).CreatedOn);
    }

    /// <summary>A new endpoint of Administration must decide on the unit limit of Rule 12: a check in the action, or an attribute.</summary>
    [Fact]
    public void Every_changing_endpoint_of_administration_checks_the_unit()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Controllers", "AdminControllers.cs"))) root = Path.GetDirectoryName(root);
        if (root is null) return;   // sources are not next to the tests
        foreach (var file in new[] { "AdminControllers.cs", "MasterControllers.cs", "MasterTablesController.cs", "ReleasePlanAdminController.cs" })
            foreach (var type in System.Text.RegularExpressions.Regex.Split(File.ReadAllText(Path.Combine(root, "Controllers", file)).Replace("\r\n", "\n"), @"(?=\[Route\()").Skip(1))
            {
                if (type[..type.IndexOf('{')].Contains("[AllUnitsOnly]")) continue;
                var ownUser = type[..type.IndexOf('{')].Contains("[OwnUnitUser]");
                foreach (var action in System.Text.RegularExpressions.Regex.Split(type, @"(?=    \[Http(?:Post|Put|Delete))").Skip(1))
                    Assert.True(action.Contains("nitAsync(") || action.Contains("scope.") || action.Contains("[AllUnitsOnly]") || action.Contains("EnsureRowsAsync") || (ownUser && action.Contains("{userId:long}")) || action.Contains("hr4u/download"), file + ": " + action.Split('\n')[0]);
            }
    }

    [Theory]
    [InlineData("POST", "PUT", "PUT")]
    [InlineData("POST", "delete", "DELETE")]
    [InlineData("POST", "GET", "POST")]
    [InlineData("POST", "", "POST")]
    [InlineData("GET", "DELETE", "GET")]    // a link must never change data
    [InlineData("PUT", "DELETE", "PUT")]
    public async Task Only_post_can_carry_another_method(string method, string header, string expected)
    {
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Request.Method = method;
        http.Request.Headers[NFA.Api.Logging.MethodOverrideMiddleware.HeaderName] = header;
        await new NFA.Api.Logging.MethodOverrideMiddleware(_ => Task.CompletedTask).InvokeAsync(http);
        Assert.Equal(expected, http.Request.Method);
    }

    [Theory]
    [InlineData("Civil & Mechanical", "CIVIL AND MECHANICAL", true)]
    [InlineData("Civil &amp; Mechanical", "Civil & Mechanical", true)]
    [InlineData("Civil \u2013 Projects", "Civil-Projects", true)]
    [InlineData("Civil\u200B Projects", "Civil Projects.", true)]
    [InlineData("Accounts (HO)", "Accounts HO", true)]
    [InlineData("Civil Projects 1", "Civil Projects 2", false)]
    [InlineData("Civil", "Civil Projects", false)]
    public void Hr4u_names_match_without_punctuation(string hr4u, string master, bool same) => Assert.Equal(same, Hr4uMasterMap.Loose(hr4u) == Hr4uMasterMap.Loose(master));
}
